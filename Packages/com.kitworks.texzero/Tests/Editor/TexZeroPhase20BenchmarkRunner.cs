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
using UnityEngine.Profiling;
using Debug = UnityEngine.Debug;

namespace KitWorks.TexZero.Tests
{
    /// <summary>
    /// Phase 20 Runtime GPU Time Optimization Profiler &amp; Empirical Benchmark Suite (RTX 3090 Ti).
    /// Covers:
    ///   1. RunBaselineAblationFromCommandLine: Pre-optimization ablation breakdown on MANUKA.
    ///   2. RunProceduralLodSheetFromCommandLine: Commit-safe 2048px close-up vs far-minified LOD visual sheet.
    ///   3. RunManukaPhase20FromCommandLine: Same-session Single MANUKA (all 5 budgets + Tex2D 1024/512 + P19 vs P20)
    ///      + 16-Avatar (4x4 Crowd) RTX 3090 Ti benchmark at 1024x1024 and 1920x1080.
    ///   4. RunClipGuardCompatPhase20FromCommandLine: Chocolat_kaihen (Real MA 1.18.7 + AAO 1.9.22),
    ///      MANUKA + CitrusWhite (Glitter -> Full, rest -> Core), and Chocolat + Apatite (Dissolve -> Full, rest -> Core).
    /// </summary>
    public static class TexZeroPhase20BenchmarkRunner
    {
        private const string DefaultManukaPrefab = "Assets/ThirdParty_LocalOnly/MANUKA/Prefab/MANUKA_lilToon.prefab";
        private const string DefaultChocolatKaihenPrefab = "Assets/Amatousagi/Chocolat/Kaihen_prefab/Chocolat_kaihen.prefab";

        // =========================================================================================
        // 1. Pre-Optimization Baseline GPU Ablation
        // =========================================================================================
        public static void RunBaselineAblationFromCommandLine()
        {
            string prefabPath = Environment.GetEnvironmentVariable("TEXZERO_MANUKA_PREFAB");
            if (string.IsNullOrEmpty(prefabPath)) prefabPath = DefaultManukaPrefab;

            string outPath = Environment.GetEnvironmentVariable("TEXZERO_P20_ABLATION_LOG");
            if (string.IsNullOrEmpty(outPath)) outPath = Path.GetFullPath("Benchmarks/p20_baseline_ablation.txt");

            RunBaselineAblation(prefabPath, outPath);
        }

        public static void RunBaselineAblation(string prefabPath, string outPath)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null) throw new FileNotFoundException("MANUKA prefab not found: " + prefabPath);

            var sb = new StringBuilder();
            sb.AppendLine($"=== Phase 20 Baseline GPU Ablation ({Application.unityVersion} | {SystemInfo.graphicsDeviceName}) ===");

            GameObject keyGo = null, fillGo = null;
            try
            {
                SetupStudioLights(out keyGo, out fillGo);

                GameObject origInst = UnityEngine.Object.Instantiate(prefab);
                Bounds b;
                try
                {
                    origInst.transform.position = Vector3.zero;
                    origInst.transform.rotation = Quaternion.identity;
                    SetLayerRecursively(origInst, 30);
                    b = ComputeAvatarBounds(origInst);
                    LogMaterialInventory(origInst, sb, "ORIGINAL");

                    ComputeManukaCameras(b, out Vector3 fullPos, out Vector3 fullLook, out Vector3 upperPos, out Vector3 upperLook,
                        out Vector3 facePos, out Vector3 faceLook, out _, out _, out _, out _);

                    MeasureGpuMs(upperPos, upperLook, 28f, 1024, 1024, 120, 60);
                    double origUpper = MeasureGpuMs(upperPos, upperLook, 28f, 1024, 1024, 30, 180);
                    double origFull = MeasureGpuMs(fullPos, fullLook, 30f, 1024, 1024, 30, 180);
                    double origFace = MeasureGpuMs(facePos, faceLook, 26f, 1024, 1024, 30, 180);
                    fillGo.SetActive(false);
                    double origUpper1L = MeasureGpuMs(upperPos, upperLook, 28f, 1024, 1024, 30, 180);
                    fillGo.SetActive(true);
                    sb.AppendLine($"[Original 40MB] Upper(2L)={origUpper:F3}ms | Full(2L)={origFull:F3}ms | Face(2L)={origFace:F3}ms | Upper(1L)={origUpper1L:F3}ms");
                }
                finally { UnityEngine.Object.DestroyImmediate(origInst); }

                GameObject dtInst = UnityEngine.Object.Instantiate(prefab);
                try
                {
                    dtInst.transform.position = Vector3.zero;
                    dtInst.transform.rotation = Quaternion.identity;
                    TexZeroEncodingCache.Clear();
                    ConfigureDataTexOptimizer(dtInst, TexZeroDataTexBudget.Budget512KB, TexZeroMaxSourceResolution.Max2048, lodOpt: false);
                    AvatarProcessor.ProcessAvatar(dtInst);
                    SetLayerRecursively(dtInst, 30);
                    b = ComputeAvatarBounds(dtInst);
                    LogMaterialInventory(dtInst, sb, "P19_DATATEX_512L3");

                    ComputeManukaCameras(b, out Vector3 fullPos, out Vector3 fullLook, out Vector3 upperPos, out Vector3 upperLook,
                        out Vector3 facePos, out Vector3 faceLook, out _, out _, out _, out _);

                    List<Material> mats = CollectUniqueMaterials(dtInst);
                    Action<string, Action<Material>> measureAblation = (name, mutator) =>
                    {
                        var backups = new Dictionary<Material, Material>();
                        foreach (Material m in mats)
                        {
                            var snap = new Material(m);
                            backups[m] = snap;
                            mutator?.Invoke(m);
                        }
                        try
                        {
                            double u = MeasureGpuMs(upperPos, upperLook, 28f, 1024, 1024, 30, 180);
                            double f = MeasureGpuMs(fullPos, fullLook, 30f, 1024, 1024, 30, 180);
                            double fc = MeasureGpuMs(facePos, faceLook, 26f, 1024, 1024, 30, 180);
                            fillGo.SetActive(false);
                            double u1 = MeasureGpuMs(upperPos, upperLook, 28f, 1024, 1024, 30, 180);
                            fillGo.SetActive(true);
                            sb.AppendLine($"[{name,-28}] Upper(2L)={u:F3}ms | Full(2L)={f:F3}ms | Face(2L)={fc:F3}ms | Upper(1L)={u1:F3}ms");
                        }
                        finally
                        {
                            foreach (var kv in backups)
                            {
                                kv.Key.CopyPropertiesFromMaterial(kv.Value);
                                UnityEngine.Object.DestroyImmediate(kv.Value);
                            }
                        }
                    };

                    measureAblation("P19 Baseline (All ON)", null);
                    measureAblation("No ProceduralDetail", m => { if (m.HasProperty("_TZ_ProcDetailStrength")) m.SetFloat("_TZ_ProcDetailStrength", 0f); });
                    measureAblation("No MicroNormal", m => { if (m.HasProperty("_TZ_MicroNormalStrength")) m.SetFloat("_TZ_MicroNormalStrength", 0f); });
                    measureAblation("No Crisp v2", m => { if (m.HasProperty("_TZ_CrispEdgeStrength")) m.SetFloat("_TZ_CrispEdgeStrength", 0f); });
                    measureAblation("No AM + No RCAS", m => {
                        if (m.HasProperty("_TZ_AntiMosaicStrength")) m.SetFloat("_TZ_AntiMosaicStrength", 0f);
                        if (m.HasProperty("_TZ_SuperResMode")) m.SetFloat("_TZ_SuperResMode", 0f);
                        if (m.HasProperty("_TZ_SuperResStrength")) m.SetFloat("_TZ_SuperResStrength", 0f);
                    });
                    measureAblation("No PostFX (AM/RCAS/MN/Cr/PD)", m => {
                        if (m.HasProperty("_TZ_AntiMosaicStrength")) m.SetFloat("_TZ_AntiMosaicStrength", 0f);
                        if (m.HasProperty("_TZ_SuperResMode")) m.SetFloat("_TZ_SuperResMode", 0f);
                        if (m.HasProperty("_TZ_SuperResStrength")) m.SetFloat("_TZ_SuperResStrength", 0f);
                        if (m.HasProperty("_TZ_MicroNormalStrength")) m.SetFloat("_TZ_MicroNormalStrength", 0f);
                        if (m.HasProperty("_TZ_CrispEdgeStrength")) m.SetFloat("_TZ_CrispEdgeStrength", 0f);
                        if (m.HasProperty("_TZ_ProcDetailStrength")) m.SetFloat("_TZ_ProcDetailStrength", 0f);
                    });
                    measureAblation("No Secondary DataTex Slots", m => {
                        string[] secs = { "_TZ_DT_SecAlpha", "_TZ_DT_SecBump0", "_TZ_DT_SecEmi", "_TZ_DT_SecEmiMask", "_TZ_DT_SecShadStr", "_TZ_DT_SecShadCol", "_TZ_DT_SecOlw", "_TZ_DT_SecRim", "_TZ_DT_SecMatCap", "_TZ_DT_SecBacklight" };
                        foreach (string p in secs) if (m.HasProperty(p)) m.SetVector(p, Vector4.zero);
                    });
                    measureAblation("Force Point (1-tap Main)", m => {
                        if (m.HasProperty("_TZ_DT_Cfg0")) { Vector4 v = m.GetVector("_TZ_DT_Cfg0"); v.z = 0f; m.SetVector("_TZ_DT_Cfg0", v); }
                    });
                    measureAblation("Point + No Sec + No Post", m => {
                        if (m.HasProperty("_TZ_DT_Cfg0")) { Vector4 v = m.GetVector("_TZ_DT_Cfg0"); v.z = 0f; m.SetVector("_TZ_DT_Cfg0", v); }
                        if (m.HasProperty("_TZ_ProcDetailStrength")) m.SetFloat("_TZ_ProcDetailStrength", 0f);
                        string[] secs = { "_TZ_DT_SecAlpha", "_TZ_DT_SecBump0", "_TZ_DT_SecEmi", "_TZ_DT_SecEmiMask", "_TZ_DT_SecShadStr", "_TZ_DT_SecShadCol", "_TZ_DT_SecOlw", "_TZ_DT_SecRim", "_TZ_DT_SecMatCap", "_TZ_DT_SecBacklight" };
                        foreach (string p in secs) if (m.HasProperty(p)) m.SetVector(p, Vector4.zero);
                    });
                    measureAblation("Outline Width=0 (No Outline)", m => {
                        if (m.HasProperty("_OutlineWidth")) m.SetFloat("_OutlineWidth", 0f);
                    });
                }
                finally { UnityEngine.Object.DestroyImmediate(dtInst); }
            }
            finally
            {
                if (keyGo != null) UnityEngine.Object.DestroyImmediate(keyGo);
                if (fillGo != null) UnityEngine.Object.DestroyImmediate(fillGo);
            }

            WriteTextFile(outPath, sb.ToString());
            Debug.Log(sb.ToString());
        }

        // =========================================================================================
        // 2. Commit-Safe Self-Generated 2048px Close-Up vs Far-Minified LOD Comparison Sheet
        // =========================================================================================
        public static void RunProceduralLodSheetFromCommandLine()
        {
            string pngOut = Environment.GetEnvironmentVariable("TEXZERO_P20_PROC_PNG");
            if (string.IsNullOrEmpty(pngOut)) pngOut = Path.GetFullPath("docs/benchmarks/comparison_sheet_phase20_lod_opt.png");
            string logOut = Environment.GetEnvironmentVariable("TEXZERO_P20_PROC_LOG");
            if (string.IsNullOrEmpty(logOut)) logOut = Path.GetFullPath("Benchmarks/p20_proc_lod.txt");

            Shader lilOpaque = Shader.Find("lilToon");
            if (lilOpaque == null) throw new InvalidOperationException("lilToon shader not found.");

            var created = new List<UnityEngine.Object>();
            var sb = new StringBuilder();
            sb.AppendLine($"=== Phase 20 Procedural 2048px Close-Up vs Far-LOD Sheet ({Application.unityVersion} | {SystemInfo.graphicsDeviceName}) ===");

            try
            {
                Mesh quad = CreateSimpleQuadMesh();
                created.Add(quad);

                var patterns = new (string label, RgbaImage img)[]
                {
                    ("PLAID 2048", ProceduralTextureFactory.CreatePlaidPattern(2048)),
                    ("ANIME 2048", ProceduralTextureFactory.CreateAnimeCostumePattern(2048))
                };

                // 4 Rows: Plaid Close 4x, Plaid Far 1/16x (128px), Anime Close 4x, Anime Far 1/16x (128px)
                // 5 Cols: HW MIP REF | P19 YCoCg (OFF) | P20 YCoCg (ON) | P19 AVQ (OFF) | P20 AVQ (ON)
                string[] rowLabels = { "PLAID CLOSE 4X", "PLAID FAR 1/16X", "ANIME CLOSE 4X", "ANIME FAR 1/16X" };
                string[] colLabels = { "HW MIP REF", "P19 YCOCG OFF", "P20 YCOCG ON", "P19 AVQ OFF", "P20 AVQ ON" };
                var cells = new RgbaImage[4, 5];
                var subs = new string[4, 5];

                for (int p = 0; p < patterns.Length; p++)
                {
                    RgbaImage srcImg = patterns[p].img;
                    Texture2D srcTex = CreateMipTexture(srcImg, $"P20ProcSrc_{p}", mipChain: false);
                    Texture2D refMipTex = CreateMipTexture(srcImg, $"P20ProcRefMip_{p}", mipChain: true);
                    created.Add(srcTex);
                    created.Add(refMipTex);

                    Material refMat = new Material(lilOpaque) { name = $"P20ProcRefMat_{p}" };
                    refMat.SetTexture("_MainTex", refMipTex);
                    refMat.SetFloat("_AsUnlit", 1f);
                    created.Add(refMat);

                    RgbaImage refClose = TexZeroBenchmarkRunner.RenderMeshWithMaterialZoom(quad, refMat, 256, Vector2.zero, 0.125f);
                    RgbaImage refFar = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, refMat, 128);

                    int rClose = p * 2;
                    int rFar = p * 2 + 1;
                    cells[rClose, 0] = refClose;
                    cells[rFar, 0] = UpscaleNearest(refFar, 256);
                    subs[rClose, 0] = "2048PX REF 4X";
                    subs[rFar, 0] = "HW TRILINEAR MIP";

                    var specs = new (int col, string tag, TexZeroMode mode, bool lodOn)[]
                    {
                        (1, "YCoCg OFF", TexZeroMode.YCoCgResidualDataTex, false),
                        (2, "YCoCg ON ", TexZeroMode.YCoCgResidualDataTex, true),
                        (3, "AVQ   OFF", TexZeroMode.AdaptiveVqBc1DataTex, false),
                        (4, "AVQ   ON ", TexZeroMode.AdaptiveVqBc1DataTex, true)
                    };

                    foreach (var sp in specs)
                    {
                        var av = new GameObject($"P20ProcAv_{p}_{sp.col}");
                        try
                        {
                            var mf = av.AddComponent<MeshFilter>();
                            mf.sharedMesh = quad;
                            var mr = av.AddComponent<MeshRenderer>();
                            var mat = new Material(lilOpaque) { name = $"P20ProcMat_{p}_{sp.col}" };
                            mat.SetTexture("_MainTex", srcTex);
                            mat.SetFloat("_AsUnlit", 1f);
                            created.Add(mat);
                            mr.sharedMaterial = mat;

                            var opt = av.AddComponent<TexZeroAvatarOptimizer>();
                            opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                            opt.DefaultMainTexMode = sp.mode;
                            opt.DataTexBudget = TexZeroDataTexBudget.Budget512KB;
                            opt.DataTexMaxSourceResolution = TexZeroMaxSourceResolution.Max2048;
                            opt.EncodingBackend = TexZeroEncodingBackend.GpuCompute;
                            opt.DefaultBlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA;
                            opt.EnableImportanceUvRepack = false;
                            opt.EnableAntiMosaic = true;
                            opt.AntiMosaicStrength = 0.85f;
                            opt.GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad;
                            opt.SuperResMode = TexZeroSuperResMode.RcasOnly;
                            opt.SuperResStrength = 0.45f;
                            opt.EnableCrispColorBoundary = true;
                            opt.CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart;
                            opt.CrispEdgeStrength = 0.85f;
                            opt.CrispEdgeThreshold = 0.12f;
                            opt.RuntimeLodOptimization = sp.lodOn;

                            TexZeroEncodingCache.Clear();
                            AvatarProcessor.ProcessAvatar(av);
                            Material conv = mr.sharedMaterial;

                            RgbaImage shotClose = TexZeroBenchmarkRunner.RenderMeshWithMaterialZoom(quad, conv, 256, Vector2.zero, 0.125f);
                            RgbaImage shotFar = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, conv, 128);
                            QualityMetrics qClose = ImageMetrics.Compute(refClose, shotClose);
                            QualityMetrics qFar = ImageMetrics.Compute(refFar, shotFar);

                            cells[rClose, sp.col] = shotClose;
                            cells[rFar, sp.col] = UpscaleNearest(shotFar, 256);
                            subs[rClose, sp.col] = $"{qClose.PsnrRgbDb:F2}DB S:{qClose.Ssim:F3}";
                            subs[rFar, sp.col] = $"{qFar.PsnrRgbDb:F2}DB S:{qFar.Ssim:F3}";
                            sb.AppendLine($"[{patterns[p].label} | {sp.tag}] Shader={conv.shader.name} | Close4x={qClose.PsnrRgbDb:F2}dB(SSIM {qClose.Ssim:F4}) | Far128px={qFar.PsnrRgbDb:F2}dB(SSIM {qFar.Ssim:F4})");
                        }
                        finally { UnityEngine.Object.DestroyImmediate(av); }
                    }
                }

                string dir = Path.GetDirectoryName(pngOut);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                RgbaImage sheet = SimplePngWriter.BuildComparisonGrid(rowLabels, colLabels, cells, subs, cellSize: 256);
                SimplePngWriter.SavePng(pngOut, sheet);
                sb.AppendLine("Saved Procedural LOD Sheet: " + pngOut);
                WriteTextFile(logOut, sb.ToString());
                Debug.Log(sb.ToString());
            }
            finally
            {
                foreach (var obj in created) if (obj != null) UnityEngine.Object.DestroyImmediate(obj);
            }
        }

        // =========================================================================================
        // 3. MANUKA Single Avatar (All 5 Budgets + Baselines) + 16-Avatar Crowd (1024p & 1080p)
        // =========================================================================================
        public static void RunManukaPhase20FromCommandLine()
        {
            string prefabPath = Environment.GetEnvironmentVariable("TEXZERO_MANUKA_PREFAB");
            if (string.IsNullOrEmpty(prefabPath)) prefabPath = DefaultManukaPrefab;
            string pngOut = Environment.GetEnvironmentVariable("TEXZERO_P20_MANUKA_PNG");
            if (string.IsNullOrEmpty(pngOut)) pngOut = Path.GetFullPath("Benchmarks/manuka_phase20_runtime_gpu.png");
            string logOut = Environment.GetEnvironmentVariable("TEXZERO_P20_MANUKA_LOG");
            if (string.IsNullOrEmpty(logOut)) logOut = Path.GetFullPath("Benchmarks/manuka_phase20_runtime_gpu.txt");

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null) throw new FileNotFoundException("MANUKA prefab not found: " + prefabPath);

            var sb = new StringBuilder();
            sb.AppendLine($"=== Phase 20 Full MANUKA Single + 16-Avatar Crowd Benchmark ({Application.unityVersion} | {SystemInfo.graphicsDeviceName}) ===");

            GameObject keyGo = null, fillGo = null;
            try
            {
                SetupStudioLights(out keyGo, out fillGo);

                // Measure Shader AB & Warm FXC for MANUKA's Core shaders vs P19 Monolithic Full shaders
                MeasureManukaShaderBundleStats(sb);

                // Define single-avatar cases
                var singleSpecs = new (string key, string header, int kind, TexZeroDataTexBudget budget, TexZeroMaxSourceResolution maxRes, bool lodOpt, int sheetCol)[]
                {
                    ("Original",      "ORIGINAL 40MB",   0, TexZeroDataTexBudget.Budget60KB,  TexZeroMaxSourceResolution.Max1024, false, 0),
                    ("Tex2D_1024",    "TEX2D 1024",      1, TexZeroDataTexBudget.Budget60KB,  TexZeroMaxSourceResolution.Max1024, false, 1),
                    ("Tex2D_512_Cv2", "TEX2D 512 CV2",   2, TexZeroDataTexBudget.Budget60KB,  TexZeroMaxSourceResolution.Max1024, false, -1),
                    ("P19_Full_512",  "P19 FULL 512L3",  3, TexZeroDataTexBudget.Budget512KB, TexZeroMaxSourceResolution.Max2048, false, 2),
                    ("P19_Full_128",  "P19 FULL 128K",   3, TexZeroDataTexBudget.Budget128KB, TexZeroMaxSourceResolution.Max1024, false, -1),
                    ("P20_Core_60",   "P20 CORE 60K",    3, TexZeroDataTexBudget.Budget60KB,  TexZeroMaxSourceResolution.Max1024, true,  -1),
                    ("P20_Core_128",  "P20 CORE 128K",   3, TexZeroDataTexBudget.Budget128KB, TexZeroMaxSourceResolution.Max1024, true,  4),
                    ("P20_Core_256",  "P20 CORE 256K",   3, TexZeroDataTexBudget.Budget256KB, TexZeroMaxSourceResolution.Max1024, true,  -1),
                    ("P20_Core_256L3","P20 CORE 256L3",  3, TexZeroDataTexBudget.Budget256KB, TexZeroMaxSourceResolution.Max2048, true,  -1),
                    ("P20_Core_512L3","P20 CORE 512L3",  3, TexZeroDataTexBudget.Budget512KB, TexZeroMaxSourceResolution.Max2048, true,  3)
                };

                string[] rowLabels = { "FULL BODY", "UPPER BODY", "FACE CLOSEUP", "EYE ZOOM", "16-AVATAR CROWD" };
                string[] colLabels = { "ORIGINAL 40MB", "TEX2D 1024", "P19 FULL 512L3", "P20 CORE 512L3", "P20 CORE 128K" };
                var cells = new RgbaImage[5, 5];
                var subs = new string[5, 5];

                RgbaImage[] origShots = null;
                Bounds refBounds = default;
                Vector3 fullPos = default, fullLook = default, upperPos = default, upperLook = default;
                Vector3 facePos = default, faceLook = default, eyePos = default, eyeLook = default, slvPos = default, slvLook = default;
                double origUpper2L = 0, origFull2L = 0, origFace2L = 0;

                sb.AppendLine("--- PART A: SINGLE MANUKA (RTX 3090 Ti, 1024x1024, 30f warmup + 180f x 3 median) ---");

                for (int i = 0; i < singleSpecs.Length; i++)
                {
                    var sp = singleSpecs[i];
                    GameObject inst = UnityEngine.Object.Instantiate(prefab);
                    try
                    {
                        inst.transform.position = Vector3.zero;
                        inst.transform.rotation = Quaternion.identity;

                        double coldEncMs = 0, totalNdmfMs = 0;
                        int coreCount = 0, fullCount = 0;
                        int shaderErrs = 0, shaderWarns = 0;

                        if (sp.kind > 0)
                        {
                            TexZeroEncodingCache.Clear();
                            if (sp.kind == 1)
                            {
                                // Standard Tex2D 1024 (Crisp OFF)
                                var opt = inst.AddComponent<TexZeroAvatarOptimizer>();
                                opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                                opt.DefaultMainTexMode = TexZeroMode.Tex2DCrispEdge;
                                opt.DefaultTex2DCrispTargetRes = TexZeroTex2DTargetResolution.Max1024;
                                opt.EnableCrispColorBoundary = false;
                                opt.DefaultSecondaryMaskPolicy = TexZeroSecondaryMaskPolicy.KeepTexture;
                                opt.DefaultEmissionPolicy = TexZeroEmissionPolicy.KeepTexture;
                                opt.DefaultNormalPolicy = TexZeroNormalPolicy.KeepTexture;
                            }
                            else if (sp.kind == 2)
                            {
                                // Tex2D 512 + Crisp v2
                                var opt = inst.AddComponent<TexZeroAvatarOptimizer>();
                                opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                                opt.DefaultMainTexMode = TexZeroMode.Tex2DCrispEdge;
                                opt.DefaultTex2DCrispTargetRes = TexZeroTex2DTargetResolution.Max512;
                                opt.EnableCrispColorBoundary = true;
                                opt.CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart;
                                opt.CrispEdgeStrength = 0.85f;
                                opt.CrispEdgeThreshold = 0.12f;
                                opt.DefaultSecondaryMaskPolicy = TexZeroSecondaryMaskPolicy.KeepTexture;
                                opt.DefaultEmissionPolicy = TexZeroEmissionPolicy.KeepTexture;
                                opt.DefaultNormalPolicy = TexZeroNormalPolicy.KeepTexture;
                            }
                            else
                            {
                                ConfigureDataTexOptimizer(inst, sp.budget, sp.maxRes, sp.lodOpt);
                            }

                            var swTot = Stopwatch.StartNew();
                            AvatarProcessor.ProcessAvatar(inst);
                            swTot.Stop();
                            totalNdmfMs = swTot.Elapsed.TotalMilliseconds;
                            TexZeroBuildReport rep = TexZeroPlugin.LastBuildReport;
                            if (rep != null && rep.TotalEncodeBreakdown != null)
                                coldEncMs = rep.TotalEncodeBreakdown.TotalEncodeMs;
                        }

                        SetLayerRecursively(inst, 30);
                        CountTiersAndShaderHealth(inst, out coreCount, out fullCount, out shaderErrs, out shaderWarns);

                        if (i == 0)
                        {
                            refBounds = ComputeAvatarBounds(inst);
                            ComputeManukaCameras(refBounds, out fullPos, out fullLook, out upperPos, out upperLook,
                                out facePos, out faceLook, out eyePos, out eyeLook, out slvPos, out slvLook);
                            // Warm RTX 3090 Ti clocks solidly once before timing Original!
                            MeasureGpuMs(upperPos, upperLook, 28f, 1024, 1024, 120, 60);
                        }

                        RgbaImage[] shots =
                        {
                            RenderCam(fullPos, fullLook, 30f, 384),
                            RenderCam(upperPos, upperLook, 28f, 384),
                            RenderCam(facePos, faceLook, 26f, 384),
                            RenderCam(eyePos, eyeLook, 15f, 384),
                            RenderCam(slvPos, slvLook, 18f, 384)
                        };

                        double u2 = MeasureGpuMs(upperPos, upperLook, 28f, 1024, 1024, 30, 180);
                        double f2 = MeasureGpuMs(fullPos, fullLook, 30f, 1024, 1024, 30, 180);
                        double fc2 = MeasureGpuMs(facePos, faceLook, 26f, 1024, 1024, 30, 180);
                        fillGo.SetActive(false);
                        double u1 = MeasureGpuMs(upperPos, upperLook, 28f, 1024, 1024, 30, 180);
                        fillGo.SetActive(true);

                        long vramBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(inst, out int texCnt);
                        double vramMb = VramEstimator.BytesToMegabytes(vramBytes);

                        if (i == 0)
                        {
                            origShots = shots;
                            origUpper2L = u2; origFull2L = f2; origFace2L = fc2;
                            sb.AppendLine($"[{sp.key,-14}] Upper2L={u2:F3}ms Full2L={f2:F3}ms Face2L={fc2:F3}ms Upper1L={u1:F3}ms | VRAM={vramMb:F2}MB ({texCnt}t) | REF");
                        }
                        else
                        {
                            QualityMetrics qFull = ImageMetrics.Compute(origShots[0], shots[0]);
                            QualityMetrics qUp = ImageMetrics.Compute(origShots[1], shots[1]);
                            QualityMetrics qFace = ImageMetrics.Compute(origShots[2], shots[2]);
                            QualityMetrics qEye = ImageMetrics.Compute(origShots[3], shots[3]);
                            QualityMetrics qSlv = ImageMetrics.Compute(origShots[4], shots[4]);
                            double dUpPct = (u2 / origUpper2L - 1.0) * 100.0;
                            double dFullPct = (f2 / origFull2L - 1.0) * 100.0;

                            sb.AppendLine(
                                $"[{sp.key,-14}] Upper2L={u2:F3}ms({dUpPct:+0.0;-0.0}%) Full2L={f2:F3}ms({dFullPct:+0.0;-0.0}%) Face2L={fc2:F3}ms Upper1L={u1:F3}ms | " +
                                $"VRAM={vramMb:F2}MB({texCnt}t) | ColdEnc={coldEncMs / 1000.0:F2}s NDMF={totalNdmfMs / 1000.0:F2}s | " +
                                $"Tier(Core={coreCount},Full={fullCount}) E={shaderErrs}/W={shaderWarns} | " +
                                $"PSNR Full={qFull.PsnrRgbDb:F2}({qFull.Ssim:F4}) Up={qUp.PsnrRgbDb:F2}({qUp.Ssim:F4}) Face={qFace.PsnrRgbDb:F2}({qFace.Ssim:F4}) Eye={qEye.PsnrRgbDb:F2}({qEye.Ssim:F4}) Slv={qSlv.PsnrRgbDb:F2}({qSlv.Ssim:F4})");
                        }

                        if (sp.sheetCol >= 0)
                        {
                            int c = sp.sheetCol;
                            cells[0, c] = shots[0];
                            cells[1, c] = shots[1];
                            cells[2, c] = shots[2];
                            cells[3, c] = shots[3];
                            if (i == 0)
                            {
                                subs[0, c] = $"{vramMb:F2}MB {f2:F3}MS";
                                subs[1, c] = $"UP:{u2:F3}MS 1L:{u1:F3}MS";
                                subs[2, c] = $"FC:{fc2:F3}MS REF";
                                subs[3, c] = "EYE CLOSEUP REF";
                            }
                            else
                            {
                                QualityMetrics qFull = ImageMetrics.Compute(origShots[0], shots[0]);
                                QualityMetrics qUp = ImageMetrics.Compute(origShots[1], shots[1]);
                                QualityMetrics qFace = ImageMetrics.Compute(origShots[2], shots[2]);
                                QualityMetrics qEye = ImageMetrics.Compute(origShots[3], shots[3]);
                                subs[0, c] = $"{vramMb:F2}MB {f2:F3}MS {qFull.PsnrRgbDb:F1}DB";
                                subs[1, c] = $"UP:{u2:F3}MS {qUp.PsnrRgbDb:F1}DB";
                                subs[2, c] = $"FC:{fc2:F3}MS {qFace.PsnrRgbDb:F1}DB";
                                subs[3, c] = $"EYE:{qEye.PsnrRgbDb:F1}DB";
                            }
                        }
                    }
                    finally { UnityEngine.Object.DestroyImmediate(inst); }
                }

                // PART B: 16-Avatar (4x4 Crowd) RTX 3090 Ti Benchmark at 1024x1024 & 1920x1080
                sb.AppendLine("--- PART B: 16-AVATAR (4x4 CROWD) VRCHAT WORLD SIMULATION (RTX 3090 Ti, 2 Lights) ---");
                var crowdSpecs = new (string key, int kind, TexZeroDataTexBudget budget, TexZeroMaxSourceResolution maxRes, bool lodOpt, int sheetCol)[]
                {
                    ("Crowd_Original",   0, TexZeroDataTexBudget.Budget60KB,  TexZeroMaxSourceResolution.Max1024, false, 0),
                    ("Crowd_Tex2D1024",  1, TexZeroDataTexBudget.Budget60KB,  TexZeroMaxSourceResolution.Max1024, false, 1),
                    ("Crowd_P19_512L3",  3, TexZeroDataTexBudget.Budget512KB, TexZeroMaxSourceResolution.Max2048, false, 2),
                    ("Crowd_P20_512L3",  3, TexZeroDataTexBudget.Budget512KB, TexZeroMaxSourceResolution.Max2048, true,  3),
                    ("Crowd_P20_128K",   3, TexZeroDataTexBudget.Budget128KB, TexZeroMaxSourceResolution.Max1024, true,  4)
                };

                float hAv = Math.Max(0.5f, refBounds.size.y);
                Vector3 crowdCamPos = new Vector3(0f, refBounds.min.y + hAv * 1.10f, 3.65f);
                Vector3 crowdLookAt = new Vector3(0f, refBounds.min.y + hAv * 0.58f, -1.60f);
                double crowdOrig1024 = 0, crowdOrig1080 = 0;

                foreach (var cs in crowdSpecs)
                {
                    var instances = new List<GameObject>(16);
                    GameObject template = UnityEngine.Object.Instantiate(prefab);
                    try
                    {
                        template.transform.position = Vector3.zero;
                        template.transform.rotation = Quaternion.identity;
                        if (cs.kind == 1)
                        {
                            var opt = template.AddComponent<TexZeroAvatarOptimizer>();
                            opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                            opt.DefaultMainTexMode = TexZeroMode.Tex2DCrispEdge;
                            opt.DefaultTex2DCrispTargetRes = TexZeroTex2DTargetResolution.Max1024;
                            opt.EnableCrispColorBoundary = false;
                            opt.DefaultSecondaryMaskPolicy = TexZeroSecondaryMaskPolicy.KeepTexture;
                            opt.DefaultEmissionPolicy = TexZeroEmissionPolicy.KeepTexture;
                            opt.DefaultNormalPolicy = TexZeroNormalPolicy.KeepTexture;
                            TexZeroEncodingCache.Clear();
                            AvatarProcessor.ProcessAvatar(template);
                        }
                        else if (cs.kind == 3)
                        {
                            ConfigureDataTexOptimizer(template, cs.budget, cs.maxRes, cs.lodOpt);
                            TexZeroEncodingCache.Clear();
                            AvatarProcessor.ProcessAvatar(template);
                        }
                        SetLayerRecursively(template, 30);

                        // Arrange 16 avatars in a 4x4 grid (x: -1.65..+1.65, z: +1.2..-3.6 -> front close, middle mid, back far)
                        for (int gz = 0; gz < 4; gz++)
                        {
                            for (int gx = 0; gx < 4; gx++)
                            {
                                GameObject clone = (gx == 0 && gz == 0) ? template : UnityEngine.Object.Instantiate(template);
                                clone.transform.position = new Vector3((gx - 1.5f) * 1.05f, 0f, 1.35f - gz * 1.55f);
                                clone.transform.rotation = Quaternion.Euler(0f, (gx - 1.5f) * -8f, 0f);
                                SetLayerRecursively(clone, 30);
                                instances.Add(clone);
                            }
                        }

                        double ms1024 = MeasureGpuMs(crowdCamPos, crowdLookAt, 38f, 1024, 1024, 30, 180);
                        double ms1080 = MeasureGpuMs(crowdCamPos, crowdLookAt, 38f, 1920, 1080, 30, 180);
                        RgbaImage crowdShot = RenderCam(crowdCamPos, crowdLookAt, 38f, 384);

                        if (cs.kind == 0)
                        {
                            crowdOrig1024 = ms1024;
                            crowdOrig1080 = ms1080;
                            sb.AppendLine($"[{cs.key,-16}] 1024p={ms1024:F3}ms ({1000.0 / ms1024:F0} FPS) | 1080p={ms1080:F3}ms ({1000.0 / ms1080:F0} FPS) | REF");
                        }
                        else
                        {
                            double d1024 = (ms1024 / crowdOrig1024 - 1.0) * 100.0;
                            double d1080 = (ms1080 / crowdOrig1080 - 1.0) * 100.0;
                            sb.AppendLine($"[{cs.key,-16}] 1024p={ms1024:F3}ms({d1024:+0.0;-0.0}%, {1000.0 / ms1024:F0} FPS) | 1080p={ms1080:F3}ms({d1080:+0.0;-0.0}%, {1000.0 / ms1080:F0} FPS)");
                        }

                        if (cs.sheetCol >= 0)
                        {
                            cells[4, cs.sheetCol] = crowdShot;
                            subs[4, cs.sheetCol] = $"1080P:{ms1080:F2}MS ({1000.0 / ms1080:F0}FPS)";
                        }
                    }
                    finally
                    {
                        foreach (var go in instances)
                            if (go != null && go != template) UnityEngine.Object.DestroyImmediate(go);
                        if (template != null) UnityEngine.Object.DestroyImmediate(template);
                    }
                }

                string pngDir = Path.GetDirectoryName(pngOut);
                if (!string.IsNullOrEmpty(pngDir)) Directory.CreateDirectory(pngDir);
                RgbaImage sheet = SimplePngWriter.BuildComparisonGrid(rowLabels, colLabels, cells, subs, cellSize: 384);
                SimplePngWriter.SavePng(pngOut, sheet);
                sb.AppendLine("Saved MANUKA Single+16-Crowd PNG: " + pngOut);
            }
            finally
            {
                if (keyGo != null) UnityEngine.Object.DestroyImmediate(keyGo);
                if (fillGo != null) UnityEngine.Object.DestroyImmediate(fillGo);
            }

            WriteTextFile(logOut, sb.ToString());
            Debug.Log(sb.ToString());
        }

        // =========================================================================================
        // 4. ClipGuardMA-Review Compatibility & Auto-Routing: Chocolat_kaihen, CitrusWhite, Apatite
        // =========================================================================================
        public static void RunClipGuardCompatPhase20FromCommandLine()
        {
            string logOut = Environment.GetEnvironmentVariable("TEXZERO_P20_COMPAT_LOG");
            if (string.IsNullOrEmpty(logOut)) logOut = Path.GetFullPath("Benchmarks/clipguard_phase20_compat.txt");

            var sb = new StringBuilder();
            sb.AppendLine($"=== Phase 20 ClipGuardMA-Review Real BOOTH Compatibility & Auto-Routing ({Application.unityVersion} | {SystemInfo.graphicsDeviceName}) ===");

            GameObject keyGo = null, fillGo = null;
            try
            {
                SetupStudioLights(out keyGo, out fillGo);

                // 4A. Chocolat_kaihen (Real MA 1.18.7 + Real AAO 1.9.22)
                RunChocolatKaihenCheck(sb);

                // 4B. MANUKA + CitrusWhite (Real Glitter -> Full, Plain -> Core)
                RunRealSpecialOutfitCheck(
                    sb,
                    "MANUKA+CitrusWhite(Glitter)",
                    "Assets/MANUKA/Prefab/MANUKA_lilToon.prefab",
                    "Assets/あいかわらぼ/CitrusWhite/manuka_CitrusWhite.prefab",
                    targetMatSubstring: "white",
                    testLiveDissolve: false);

                // 4C. Chocolat + Apatite (Real Dissolve -> Full, Plain -> Core)
                RunRealSpecialOutfitCheck(
                    sb,
                    "Chocolat+Apatite(Dissolve)",
                    "Assets/Amatousagi/Chocolat/Chocolat.prefab",
                    "Assets/Siromori/Apatite/Chocolat/Apatite_A.prefab",
                    targetMatSubstring: "Mat_UV1_Shirts_A",
                    testLiveDissolve: true);
            }
            finally
            {
                if (keyGo != null) UnityEngine.Object.DestroyImmediate(keyGo);
                if (fillGo != null) UnityEngine.Object.DestroyImmediate(fillGo);
            }

            WriteTextFile(logOut, sb.ToString());
            Debug.Log(sb.ToString());
        }

        private static void RunChocolatKaihenCheck(StringBuilder sb)
        {
            sb.AppendLine("--- 4A. Chocolat_kaihen (Real MA 1.18.7 + Real AAO 1.9.22) ---");
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(DefaultChocolatKaihenPrefab);
            if (prefab == null) { sb.AppendLine("SKIP: Chocolat_kaihen prefab not found."); return; }

            var cases = new (string label, bool isOrig, bool lodOpt)[]
            {
                ("Orig_MA_AAO",     true,  false),
                ("P19_Full_512L3",  false, false),
                ("P20_Core_512L3",  false, true)
            };

            Bounds b = default;
            RgbaImage origFull = null, origFace = null, origCheek = null, origEye = null;
            double origCheekGb = 0;

            for (int i = 0; i < cases.Length; i++)
            {
                var cs = cases[i];
                GameObject inst = UnityEngine.Object.Instantiate(prefab);
                int mipW = 0, aaoW = 0;
                Application.LogCallback onLog = (cond, stack, type) =>
                {
                    if (type == LogType.Warning && cond != null)
                    {
                        if (cond.IndexOf("Mip", StringComparison.OrdinalIgnoreCase) >= 0) mipW++;
                        if (cond.IndexOf("AAO", StringComparison.OrdinalIgnoreCase) >= 0 || cond.IndexOf("TraceAndOptimize", StringComparison.OrdinalIgnoreCase) >= 0) aaoW++;
                    }
                };
                Application.logMessageReceived += onLog;
                try
                {
                    inst.transform.position = Vector3.zero;
                    inst.transform.rotation = Quaternion.identity;
                    double coldEncMs = 0, totMs = 0;
                    if (!cs.isOrig)
                    {
                        TexZeroEncodingCache.Clear();
                        ConfigureDataTexOptimizer(inst, TexZeroDataTexBudget.Budget512KB, TexZeroMaxSourceResolution.Max2048, cs.lodOpt);
                    }
                    var sw = Stopwatch.StartNew();
                    AvatarProcessor.ProcessAvatar(inst);
                    sw.Stop();
                    totMs = sw.Elapsed.TotalMilliseconds;
                    if (!cs.isOrig && TexZeroPlugin.LastBuildReport?.TotalEncodeBreakdown != null)
                        coldEncMs = TexZeroPlugin.LastBuildReport.TotalEncodeBreakdown.TotalEncodeMs;

                    SetLayerRecursively(inst, 30);
                    if (i == 0) b = ComputeAvatarBounds(inst);
                    float h = Math.Max(0.5f, b.size.y);
                    Vector3 c = b.center;
                    float maxY = b.max.y, minY = b.min.y;
                    Vector3 fullPos = new Vector3(c.x, c.y, c.z + h * 1.65f);
                    Vector3 upperPos = new Vector3(c.x, minY + h * 0.68f, c.z + h * 0.72f);
                    Vector3 upperLook = new Vector3(c.x, minY + h * 0.66f, c.z);
                    Vector3 facePos = new Vector3(c.x, maxY - h * 0.145f, c.z + h * 0.36f);
                    Vector3 faceLook = new Vector3(c.x, maxY - h * 0.145f, c.z);
                    Vector3 cheekPos = new Vector3(c.x + h * 0.022f, maxY - h * 0.178f, c.z + h * 0.21f);
                    Vector3 cheekLook = new Vector3(c.x + h * 0.018f, maxY - h * 0.178f, c.z + h * 0.02f);
                    Vector3 eyePos = new Vector3(c.x + h * 0.025f, maxY - h * 0.145f, c.z + h * 0.22f);
                    Vector3 eyeLook = new Vector3(c.x + h * 0.020f, maxY - h * 0.145f, c.z + h * 0.03f);

                    if (i == 0) MeasureGpuMs(upperPos, upperLook, 28f, 1024, 1024, 120, 60);

                    RgbaImage fShot = RenderCam(fullPos, c, 30f, 384);
                    RgbaImage fcShot = RenderCam(facePos, faceLook, 26f, 384);
                    RgbaImage ckShot = RenderCam(cheekPos, cheekLook, 17f, 384);
                    RgbaImage eyShot = RenderCam(eyePos, eyeLook, 15f, 384);

                    double u2 = MeasureGpuMs(upperPos, upperLook, 28f, 1024, 1024, 30, 180);
                    double f2 = MeasureGpuMs(fullPos, c, 30f, 1024, 1024, 30, 180);

                    int totalBs = 0;
                    foreach (var smr in inst.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        if (smr != null && smr.sharedMesh != null) totalBs += smr.sharedMesh.blendShapeCount;

                    long vram = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(inst, out int tCnt);
                    CountTiersAndShaderHealth(inst, out int coreCnt, out int fullCnt, out int sErr, out int sWarn);
                    MeasureCheekColorMean(ckShot, out double mr, out double mg, out double mb);

                    if (i == 0)
                    {
                        origFull = fShot; origFace = fcShot; origCheek = ckShot; origEye = eyShot;
                        origCheekGb = mg - mb;
                        sb.AppendLine($"[{cs.label,-15}] Upper2L={u2:F3}ms Full2L={f2:F3}ms | VRAM={VramEstimator.BytesToMegabytes(vram):F2}MB({tCnt}t) | BS={totalBs} | CheekRGB=({mr:F3},{mg:F3},{mb:F3}) | MipW={mipW} AaoW={aaoW}");
                    }
                    else
                    {
                        double pFull = ImageMetrics.Compute(origFull, fShot).PsnrRgbDb;
                        double pFace = ImageMetrics.Compute(origFace, fcShot).PsnrRgbDb;
                        double pCheek = ImageMetrics.Compute(origCheek, ckShot).PsnrRgbDb;
                        double pEye = ImageMetrics.Compute(origEye, eyShot).PsnrRgbDb;
                        double dGb = (mg - mb) - origCheekGb;
                        sb.AppendLine(
                            $"[{cs.label,-15}] Upper2L={u2:F3}ms Full2L={f2:F3}ms | VRAM={VramEstimator.BytesToMegabytes(vram):F2}MB({tCnt}t) | " +
                            $"ColdEnc={coldEncMs / 1000.0:F2}s NDMF={totMs / 1000.0:F2}s | Tier(Core={coreCnt},Full={fullCnt}) E={sErr}/W={sWarn} MipW={mipW} AaoW={aaoW} | " +
                            $"BS={totalBs} | Full={pFull:F2}dB Face={pFace:F2}dB Cheek={pCheek:F2}dB Eye={pEye:F2}dB d(G-B)={dGb:+0.0000;-0.0000}");
                        if (cs.lodOpt) LogMaterialInventory(inst, sb, "CHOCOLAT_KAIHEN_P20_CORE");
                    }
                }
                finally
                {
                    Application.logMessageReceived -= onLog;
                    UnityEngine.Object.DestroyImmediate(inst);
                }
            }
        }

        private static void RunRealSpecialOutfitCheck(
            StringBuilder sb,
            string title,
            string basePrefabPath,
            string addonPrefabPath,
            string targetMatSubstring,
            bool testLiveDissolve)
        {
            sb.AppendLine($"--- 4B/C. {title} ---");
            GameObject basePref = AssetDatabase.LoadAssetAtPath<GameObject>(basePrefabPath);
            GameObject addonPref = AssetDatabase.LoadAssetAtPath<GameObject>(addonPrefabPath);
            if (basePref == null || addonPref == null) { sb.AppendLine($"SKIP: missing prefab(s) {basePrefabPath} / {addonPrefabPath}"); return; }

            Bounds b = default;
            Vector3 fullPos = default, upperPos = default, upperLook = default, lookC = default;
            RgbaImage origFull = null, origUp = null, origDis = null;
            double origU2 = 0;
            long origVram = 0;

            // 1. Original (instantiate, process MA/AAO, render, destroy — clone materials before touching Glitter/Dissolve!)
            {
                GameObject origRoot = UnityEngine.Object.Instantiate(basePref);
                var clonedMats = new List<Material>();
                try
                {
                    origRoot.transform.position = Vector3.zero;
                    origRoot.transform.rotation = Quaternion.identity;
                    GameObject addonOrig = UnityEngine.Object.Instantiate(addonPref, origRoot.transform);
                    addonOrig.transform.localPosition = Vector3.zero;
                    addonOrig.transform.localRotation = Quaternion.identity;
                    addonOrig.transform.localScale = Vector3.one;

                    AvatarProcessor.ProcessAvatar(origRoot);
                    SetLayerRecursively(origRoot, 30);
                    origVram = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(origRoot, out _);

                    // Clone shared materials on origRoot so freezing glitter or testing live Dissolve NEVER mutates source assets!
                    CloneAllMaterialsInPlace(origRoot, clonedMats);
                    FreezeGlitterSpeed(origRoot);

                    b = ComputeAvatarBounds(origRoot);
                    float h = Math.Max(0.5f, b.size.y);
                    lookC = b.center;
                    fullPos = new Vector3(lookC.x, b.min.y + h * 0.52f, lookC.z + h * 1.48f);
                    upperPos = new Vector3(lookC.x, b.min.y + h * 0.62f, lookC.z + h * 0.68f);
                    upperLook = new Vector3(lookC.x, b.min.y + h * 0.60f, lookC.z);

                    origFull = RenderCam(fullPos, new Vector3(lookC.x, b.min.y + h * 0.50f, lookC.z), 38f, 384);
                    origUp = RenderCam(upperPos, upperLook, 32f, 384);
                    origU2 = MeasureGpuMs(upperPos, upperLook, 32f, 1024, 1024, 30, 180);
                    if (testLiveDissolve)
                    {
                        SetDissolveValueOnMatchingMaterials(origRoot, targetMatSubstring, 0.45f);
                        origDis = RenderCam(upperPos, upperLook, 32f, 384);
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(origRoot);
                    foreach (var cm in clonedMats) if (cm != null) UnityEngine.Object.DestroyImmediate(cm);
                }
            }

            // 2. Phase 20 Core+Full Auto-Routed DataTex 256KB
            {
                GameObject p20Root = UnityEngine.Object.Instantiate(basePref);
                try
                {
                    p20Root.transform.position = Vector3.zero;
                    p20Root.transform.rotation = Quaternion.identity;
                    GameObject addonP20 = UnityEngine.Object.Instantiate(addonPref, p20Root.transform);
                    addonP20.transform.localPosition = Vector3.zero;
                    addonP20.transform.localRotation = Quaternion.identity;
                    addonP20.transform.localScale = Vector3.one;

                    TexZeroEncodingCache.Clear();
                    ConfigureDataTexOptimizer(p20Root, TexZeroDataTexBudget.Budget256KB, TexZeroMaxSourceResolution.Max1024, lodOpt: true);
                    var sw = Stopwatch.StartNew();
                    AvatarProcessor.ProcessAvatar(p20Root);
                    sw.Stop();

                    SetLayerRecursively(p20Root, 30);
                    FreezeGlitterSpeed(p20Root);

                    float h = Math.Max(0.5f, b.size.y);
                    RgbaImage p20Full = RenderCam(fullPos, new Vector3(lookC.x, b.min.y + h * 0.50f, lookC.z), 38f, 384);
                    RgbaImage p20Up = RenderCam(upperPos, upperLook, 32f, 384);
                    double p20U2 = MeasureGpuMs(upperPos, upperLook, 32f, 1024, 1024, 30, 180);
                    RgbaImage p20Dis = null;
                    if (testLiveDissolve)
                    {
                        SetDissolveValueOnMatchingMaterials(p20Root, targetMatSubstring, 0.45f);
                        p20Dis = RenderCam(upperPos, upperLook, 32f, 384);
                    }

                    CountTiersAndShaderHealth(p20Root, out int coreCnt, out int fullCnt, out int sErr, out int sWarn);
                    long p20Vram = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(p20Root, out _);

                    string targetShader = "<not-found>";
                    foreach (Material m in CollectUniqueMaterials(p20Root))
                    {
                        if (m.name.IndexOf(targetMatSubstring, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            targetShader = m.shader != null ? m.shader.name : "<null>";
                            break;
                        }
                    }

                    QualityMetrics qFull = ImageMetrics.Compute(origFull, p20Full);
                    QualityMetrics qUp = ImageMetrics.Compute(origUp, p20Up);
                    string disInfo = testLiveDissolve && origDis != null && p20Dis != null
                        ? $" | Dissolve0.45={ImageMetrics.Compute(origDis, p20Dis).PsnrRgbDb:F2}dB"
                        : "";

                    sb.AppendLine(
                        $"[{title}] OrigUp={origU2:F3}ms -> P20Up={p20U2:F3}ms ({(p20U2 / origU2 - 1.0) * 100.0:+0.0;-0.0}%) | " +
                        $"VRAM={VramEstimator.BytesToMegabytes(origVram):F2}->{VramEstimator.BytesToMegabytes(p20Vram):F2}MB | " +
                        $"Target('{targetMatSubstring}')='{targetShader}' | Tier(Core={coreCnt},Full={fullCnt}) E={sErr}/W={sWarn} | " +
                        $"Full={qFull.PsnrRgbDb:F2}dB(SSIM {qFull.Ssim:F4}) Upper={qUp.PsnrRgbDb:F2}dB{disInfo} | NDMF={sw.Elapsed.TotalSeconds:F2}s");
                    LogMaterialInventory(p20Root, sb, title);
                }
                finally { UnityEngine.Object.DestroyImmediate(p20Root); }
            }
        }

        private static void CloneAllMaterialsInPlace(GameObject root, List<Material> created)
        {
            var map = new Dictionary<Material, Material>();
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                Material[] mats = r.sharedMaterials;
                if (mats == null) continue;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null) continue;
                    if (!map.TryGetValue(mats[i], out Material clone))
                    {
                        clone = new Material(mats[i]) { name = mats[i].name + "_OrigClone" };
                        map[mats[i]] = clone;
                        created.Add(clone);
                    }
                    mats[i] = clone;
                    changed = true;
                }
                if (changed) r.sharedMaterials = mats;
            }
        }

        private static void FreezeGlitterSpeed(GameObject root)
        {
            foreach (Material m in CollectUniqueMaterials(root))
            {
                if (m != null && m.HasProperty("_GlitterParams2"))
                {
                    Vector4 gp2 = m.GetVector("_GlitterParams2");
                    if (Mathf.Abs(gp2.x) > 1e-5f) { gp2.x = 0f; m.SetVector("_GlitterParams2", gp2); }
                }
            }
        }

        private static void SetDissolveValueOnMatchingMaterials(GameObject root, string matSub, float disVal)
        {
            foreach (Material m in CollectUniqueMaterials(root))
            {
                if (m.name.IndexOf(matSub, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (m.HasProperty("_Main2ndDissolveParams"))
                    {
                        Vector4 p2 = m.GetVector("_Main2ndDissolveParams");
                        m.SetVector("_Main2ndDissolveParams", new Vector4(p2.x > 0.5f ? p2.x : 1f, p2.y, disVal, 0.10f));
                    }
                    if (m.HasProperty("_DissolveParams") && m.GetVector("_DissolveParams").x > 0.5f)
                    {
                        Vector4 v = m.GetVector("_DissolveParams");
                        v.z = disVal;
                        m.SetVector("_DissolveParams", v);
                    }
                }
            }
        }

        private static void MeasureManukaShaderBundleStats(StringBuilder sb)
        {
            sb.AppendLine("--- SHADER AB & WARM FXC STATS (68 Variants, LZ4) ---");
            bool prevStrip = TexZeroShaderVariantStripper.Enabled;
            bool prevLowAdd = TexZeroShaderVariantStripper.StripLowPriorityAddVariants;
            string tempOut = Path.Combine(Path.GetTempPath(), "TexZeroP20BenchAB_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempOut);
            try
            {
                TexZeroShaderVariantStripper.Enabled = true;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = true;

                // Compare single TransparentOutline across Full / AvqCore / YCoCgCore + MANUKA referenced set!
                var sets = new (string name, (LilToonRenderVariant v, DataTexShaderTier t)[] shaders)[]
                {
                    ("Full_TransOut",       new[] { (LilToonRenderVariant.TransparentOutline, DataTexShaderTier.Full) }),
                    ("AvqCore_TransOut",    new[] { (LilToonRenderVariant.TransparentOutline, DataTexShaderTier.AvqCore) }),
                    ("YCoCgCore_TransOut",  new[] { (LilToonRenderVariant.TransparentOutline, DataTexShaderTier.YCoCgCore) }),
                    ("MANUKA_P19_FullSet",  new[] { (LilToonRenderVariant.OpaqueOutline, DataTexShaderTier.Full), (LilToonRenderVariant.Transparent, DataTexShaderTier.Full), (LilToonRenderVariant.TransparentOutline, DataTexShaderTier.Full) }),
                    ("MANUKA_P20_CoreSet",  new[] { (LilToonRenderVariant.OpaqueOutline, DataTexShaderTier.YCoCgCore), (LilToonRenderVariant.Transparent, DataTexShaderTier.YCoCgCore), (LilToonRenderVariant.OpaqueOutline, DataTexShaderTier.AvqCore), (LilToonRenderVariant.TransparentOutline, DataTexShaderTier.AvqCore) })
                };

                foreach (var s in sets)
                {
                    var paths = new List<string>();
                    foreach (var pair in s.shaders)
                    {
                        Shader sh = TexZeroShaderResolver.FindDataTexShader(pair.v, pair.t);
                        string p = AssetDatabase.GetAssetPath(sh);
                        if (!string.IsNullOrEmpty(p) && !paths.Contains(p)) paths.Add(p);
                    }
                    // Pass 0 warm-up, Pass 1 timed warm FXC
                    for (int pass = 0; pass < 2; pass++)
                    {
                        TexZeroShaderVariantStripper.ResetStats();
                        string abName = $"p20_{s.name.ToLowerInvariant()}_{pass}.ab";
                        var builds = new[] { new AssetBundleBuild { assetBundleName = abName, assetNames = paths.ToArray() } };
                        var sw = Stopwatch.StartNew();
                        BuildPipeline.BuildAssetBundles(tempOut, builds, BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle, EditorUserBuildSettings.activeBuildTarget);
                        sw.Stop();
                        if (pass == 1)
                        {
                            long abBytes = new FileInfo(Path.Combine(tempOut, abName)).Length;
                            sb.AppendLine($"  [{s.name,-20}] Shaders={paths.Count} | WarmFXC={sw.Elapsed.TotalSeconds:F2}s | Variants={TexZeroShaderVariantStripper.LastBuildRemainingVariants} | ShaderAB(LZ4)={abBytes / 1024.0:F1} KB");
                        }
                    }
                }
            }
            finally
            {
                TexZeroShaderVariantStripper.Enabled = prevStrip;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = prevLowAdd;
                if (Directory.Exists(tempOut)) Directory.Delete(tempOut, true);
            }
        }

        private static void ConfigureDataTexOptimizer(GameObject root, TexZeroDataTexBudget budget, TexZeroMaxSourceResolution maxRes, bool lodOpt)
        {
            var opt = root.AddComponent<TexZeroAvatarOptimizer>();
            opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            opt.DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
            opt.DataTexBudget = budget;
            opt.DataTexMaxSourceResolution = maxRes;
            opt.EncodingBackend = TexZeroEncodingBackend.GpuCompute;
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
            opt.RuntimeLodOptimization = lodOpt;
        }

        private static void ComputeManukaCameras(
            Bounds b,
            out Vector3 fullPos, out Vector3 fullLook,
            out Vector3 upperPos, out Vector3 upperLook,
            out Vector3 facePos, out Vector3 faceLook,
            out Vector3 eyePos, out Vector3 eyeLook,
            out Vector3 slvPos, out Vector3 slvLook)
        {
            float h = Math.Max(0.5f, b.size.y);
            Vector3 c = b.center;
            float minY = b.min.y, maxY = b.max.y;
            fullPos = new Vector3(c.x, c.y, c.z + h * 1.65f); fullLook = c;
            upperPos = new Vector3(c.x, minY + h * 0.68f, c.z + h * 0.72f); upperLook = new Vector3(c.x, minY + h * 0.66f, c.z);
            facePos = new Vector3(c.x, maxY - h * 0.14f, c.z + h * 0.36f); faceLook = new Vector3(c.x, maxY - h * 0.14f, c.z);
            eyePos = new Vector3(c.x + h * 0.025f, maxY - h * 0.132f, c.z + h * 0.22f); eyeLook = new Vector3(c.x + h * 0.020f, maxY - h * 0.134f, c.z + h * 0.03f);
            slvPos = new Vector3(c.x - h * 0.11f, minY + h * 0.64f, c.z + h * 0.34f); slvLook = new Vector3(c.x - h * 0.09f, minY + h * 0.63f, c.z);
        }

        private static void CountTiersAndShaderHealth(GameObject root, out int coreCount, out int fullCount, out int errs, out int warns)
        {
            coreCount = 0; fullCount = 0; errs = 0; warns = 0;
            var checkedShaders = new HashSet<Shader>();
            foreach (Material m in CollectUniqueMaterials(root))
            {
                if (m.shader == null) continue;
                string sn = m.shader.name ?? "";
                if (sn.StartsWith("TexZero/lilToonDataTexAvq", StringComparison.Ordinal) ||
                    sn.StartsWith("TexZero/lilToonDataTexYCoCg", StringComparison.Ordinal))
                    coreCount++;
                else if (sn.StartsWith("TexZero/lilToonDataTex", StringComparison.Ordinal))
                    fullCount++;

                if (checkedShaders.Add(m.shader))
                {
                    ShaderMessage[] msgs = ShaderUtil.GetShaderMessages(m.shader);
                    if (msgs != null)
                    {
                        for (int i = 0; i < msgs.Length; i++)
                        {
                            if (msgs[i].severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error) errs++;
                            else if (msgs[i].severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Warning) warns++;
                        }
                    }
                }
            }
        }

        private static void MeasureCheekColorMean(RgbaImage cheekShot, out double mr, out double mg, out double mb)
        {
            int x0 = (int)(cheekShot.Width * 0.35f), x1 = (int)(cheekShot.Width * 0.65f);
            int y0 = (int)(cheekShot.Height * 0.35f), y1 = (int)(cheekShot.Height * 0.65f);
            double sr = 0, sg = 0, sbv = 0;
            int cnt = 0;
            for (int y = y0; y < y1; y++)
            {
                for (int x = x0; x < x1; x++)
                {
                    Float4 px = cheekShot.GetPixel(x, y);
                    if (px.X > 0.65f && px.Y > 0.55f && px.Z > 0.55f)
                    {
                        sr += px.X; sg += px.Y; sbv += px.Z; cnt++;
                    }
                }
            }
            if (cnt == 0) { mr = mg = mb = 0; return; }
            mr = sr / cnt; mg = sg / cnt; mb = sbv / cnt;
        }

        private static Texture2D CreateMipTexture(RgbaImage img, string name, bool mipChain)
        {
            var tex = new Texture2D(img.Width, img.Height, TextureFormat.RGBA32, mipChain, false)
            {
                name = name,
                filterMode = mipChain ? FilterMode.Trilinear : FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            int n = img.Width * img.Height;
            var cols = new Color[n];
            for (int i = 0; i < n; i++)
            {
                int o = i * 4;
                cols[i] = new Color(img.Pixels[o], img.Pixels[o + 1], img.Pixels[o + 2], img.Pixels[o + 3]);
            }
            tex.SetPixels(cols);
            tex.Apply(mipChain, false);
            return tex;
        }

        private static Mesh CreateSimpleQuadMesh()
        {
            var m = new Mesh { name = "P20SimpleQuad" };
            m.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f) };
            m.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
            m.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            return m;
        }

        private static RgbaImage UpscaleNearest(RgbaImage src, int dstSize)
        {
            var dst = new RgbaImage(dstSize, dstSize);
            for (int y = 0; y < dstSize; y++)
            {
                int sy = Math.Min(src.Height - 1, (y * src.Height) / dstSize);
                for (int x = 0; x < dstSize; x++)
                {
                    int sx = Math.Min(src.Width - 1, (x * src.Width) / dstSize);
                    dst.SetPixel(x, y, src.GetPixel(sx, sy));
                }
            }
            return dst;
        }

        private static void WriteTextFile(string outPath, string content)
        {
            string dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(outPath, content, new UTF8Encoding(false));
        }

        private static RgbaImage RenderCam(Vector3 camPos, Vector3 lookAt, float fov, int size)
        {
            var camGo = new GameObject("P20RenderCam");
            RenderTexture rt = RenderTexture.GetTemporary(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture prev = RenderTexture.active;
            try
            {
                var cam = camGo.AddComponent<Camera>();
                cam.orthographic = false;
                cam.fieldOfView = fov;
                cam.nearClipPlane = 0.03f;
                cam.farClipPlane = 40f;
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

        private static List<Material> CollectUniqueMaterials(GameObject root)
        {
            var list = new List<Material>();
            var seen = new HashSet<Material>();
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                foreach (Material m in r.sharedMaterials)
                    if (m != null && seen.Add(m)) list.Add(m);
            }
            return list;
        }

        private static void LogMaterialInventory(GameObject root, StringBuilder sb, string tag)
        {
            sb.AppendLine($"--- Material Inventory ({tag}) ---");
            foreach (Material m in CollectUniqueMaterials(root))
            {
                string sh = m.shader != null ? m.shader.name : "<null>";
                var feats = new List<string>();
                string[] check = { "_UseShadow", "_UseBumpMap", "_UseBump2ndMap", "_UseRim", "_UseRimShade", "_UseBacklight", "_UseReflection", "_UseMatCap", "_UseMatCap2nd", "_UseEmission", "_UseEmission2nd", "_UseMain2ndTex", "_UseMain3rdTex", "_UseGlitter", "_UseAudioLink", "_AlphaMaskMode" };
                foreach (string p in check)
                    if (m.HasProperty(p) && m.GetFloat(p) > 0.5f) feats.Add(p);
                if (m.HasProperty("_DissolveParams") && m.GetVector("_DissolveParams").x > 0.5f) feats.Add("_Dissolve");
                string dtInfo = "";
                if (m.HasProperty("_TZ_DT_Cfg0"))
                {
                    Vector4 c0 = m.GetVector("_TZ_DT_Cfg0");
                    dtInfo = $" kind={c0.x:F0} flags={c0.y:F0} filt={c0.z:F0}";
                }
                sb.AppendLine($"  mat='{m.name}' shader='{sh}'{dtInfo} feats=[{string.Join(",", feats)}]");
            }
        }

        private static double MeasureGpuMs(Vector3 camPos, Vector3 lookAt, float fov, int w, int h, int warmup, int samples)
        {
            var camGo = new GameObject("P20PerfCam");
            RenderTexture rt = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var syncTex = new Texture2D(1, 1, TextureFormat.RGBA32, false, false);
            RenderTexture prev = RenderTexture.active;
            try
            {
                var cam = camGo.AddComponent<Camera>();
                cam.orthographic = false;
                cam.fieldOfView = fov;
                cam.nearClipPlane = 0.03f;
                cam.farClipPlane = 40f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.16f, 0.18f, 0.22f, 1f);
                cam.cullingMask = 1 << 30;
                cam.targetTexture = rt;
                cam.transform.position = camPos;
                cam.transform.LookAt(lookAt, Vector3.up);

                for (int i = 0; i < warmup; i++) cam.Render();
                RenderTexture.active = rt;
                syncTex.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);

                var setMs = new double[3];
                for (int s = 0; s < 3; s++)
                {
                    var sw = Stopwatch.StartNew();
                    for (int i = 0; i < samples; i++) cam.Render();
                    RenderTexture.active = rt;
                    syncTex.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
                    sw.Stop();
                    setMs[s] = sw.Elapsed.TotalMilliseconds / samples;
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

        private static void SetupStudioLights(out GameObject keyGo, out GameObject fillGo)
        {
            keyGo = new GameObject("P20KeyLight");
            var key = keyGo.AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.15f;
            key.color = new Color(1.0f, 0.98f, 0.96f);
            keyGo.transform.rotation = Quaternion.Euler(28f, 155f, 0f);

            fillGo = new GameObject("P20FillLight");
            var fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.45f;
            fill.color = new Color(0.88f, 0.92f, 1.0f);
            fillGo.transform.rotation = Quaternion.Euler(12f, -145f, 0f);

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.48f);
        }

        private static Bounds ComputeAvatarBounds(GameObject root)
        {
            bool hasBounds = false;
            var bounds = new Bounds(Vector3.zero, Vector3.one);
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || !r.gameObject.activeInHierarchy || !r.enabled) continue;
                if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null)
                {
                    smr.updateWhenOffscreen = true;
                    var baked = new Mesh();
                    smr.BakeMesh(baked);
                    Bounds b = baked.bounds;
                    b.center = smr.transform.TransformPoint(b.center);
                    UnityEngine.Object.DestroyImmediate(baked);
                    if (!hasBounds) { bounds = b; hasBounds = true; } else bounds.Encapsulate(b);
                }
                else if (r is MeshRenderer mr)
                {
                    if (!hasBounds) { bounds = mr.bounds; hasBounds = true; } else bounds.Encapsulate(mr.bounds);
                }
            }
            return bounds;
        }

        private static void SetLayerRecursively(GameObject go, int layer)
        {
            if (go == null) return;
            go.layer = layer;
            foreach (Transform ch in go.transform) SetLayerRecursively(ch.gameObject, layer);
        }
    }
}
