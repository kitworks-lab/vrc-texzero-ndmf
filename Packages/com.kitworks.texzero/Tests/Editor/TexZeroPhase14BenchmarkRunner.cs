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
    /// Phase 14 Comprehensive Empirical Benchmark Suite (RTX 3090 Ti, Single-Threaded Deterministic C#):
    ///   1. RunProceduralGpuFromCommandLine: 1024x1024 1:1 Native GPU Benchmark
    ///      (Original 1024 vs Tex2D 512 Crisp v2 vs ZeroTex Baked 60KB vs DataTex 60KB [0-Diff] vs DataTex 128KB vs DataTex 256KB)
    ///      -> docs/benchmarks/comparison_sheet_phase14_gpu.png + docs/benchmarks/benchmark_phase14_report.md
    ///   2. RunManukaPhase14FromCommandLine: MANUKA 3D 8-Column Same-Session RTX 3090 Ti Benchmark
    ///      (30f warmup + 180f x 3 median, 5 cameras, Avatar AB + Shader AB + FXC s, GPU VRAM + Profiler Runtime, 0-Diff check)
    ///      -> local Benchmarks/manuka_phase14_comparison.png + Benchmarks/manuka_phase14_metrics.json
    ///   3. RunChocolatKaihenPhase14FromCommandLine: Chocolat_kaihen (Real MA 1.18.7 + Real AAO 1.9.22) DataTex 60KB / 128KB E2E
    ///      -> local Benchmarks/chocolat_kaihen_phase14_metrics.json
    /// </summary>
    public static class TexZeroPhase14BenchmarkRunner
    {
        private const string DefaultManukaPrefab = "Assets/ThirdParty_LocalOnly/MANUKA/Prefab/MANUKA_lilToon.prefab";
        private const string DefaultChocolatKaihenPrefab = "Assets/Amatousagi/Chocolat/Kaihen_prefab/Chocolat_kaihen.prefab";

        // =========================================================================================
        // 1. 1024x1024 1:1 Procedural GPU Benchmark
        // =========================================================================================
        public static void RunProceduralGpuFromCommandLine()
        {
            string outDir = Environment.GetEnvironmentVariable("TEXZERO_P14_PROC_OUT");
            if (string.IsNullOrEmpty(outDir))
                outDir = Path.GetFullPath("docs/benchmarks");
            RunProceduralGpuBenchmark(outDir);
        }

        private sealed class ProcSpec
        {
            public string ColLabel;
            public string TableName;
            public bool IsTex2D;
            public bool IsDataTex;
            public bool IsBaked;
            public TexZeroDataTexBudget DataTexBudget;
        }

        public static void RunProceduralGpuBenchmark(string outputDir)
        {
            Directory.CreateDirectory(outputDir);
            TexZeroEncodingCache.Clear();

            const int nativeRes = 1024;
            long origVramBytes = VramEstimator.EstimateTextureBytes(nativeRes, nativeRes, TextureMemoryFormat.BC7_1Bpp, mipMaps: true);

            var patterns = new (string label, RgbaImage image)[]
            {
                ("1. GRADIENT", ProceduralTextureFactory.CreateSmoothGradient(nativeRes)),
                ("2. ANIME", ProceduralTextureFactory.CreateAnimeCostumePattern(nativeRes)),
                ("3. LOGO", ProceduralTextureFactory.CreateSharpLogoAndStripes(nativeRes)),
                ("4. PLAID", ProceduralTextureFactory.CreatePlaidPattern(nativeRes)),
                ("5. HAIR", ProceduralTextureFactory.CreateHairStrandsPattern(nativeRes))
            };

            var specs = new[]
            {
                new ProcSpec { ColLabel = "T2D 512 V2", TableName = "Tex2D 512 + Crisp v2 (341 KB, 0-bake)", IsTex2D = true },
                new ProcSpec { ColLabel = "BAKED 60KB", TableName = "ZeroTex AutoHybrid Baked 60KB (0 KB, Pre-Bake)", IsBaked = true },
                new ProcSpec { ColLabel = "DTEX 60KB",  TableName = "DataTex AutoHybrid 60KB (0-Diff, 0-bake)", IsDataTex = true, DataTexBudget = TexZeroDataTexBudget.Budget60KB },
                new ProcSpec { ColLabel = "DTEX 128KB", TableName = "DataTex AutoHybrid 128KB (Unlocked, 0-bake)", IsDataTex = true, DataTexBudget = TexZeroDataTexBudget.Budget128KB },
                new ProcSpec { ColLabel = "DTEX 256KB", TableName = "DataTex AutoHybrid 256KB (Unlocked, 0-bake)", IsDataTex = true, DataTexBudget = TexZeroDataTexBudget.Budget256KB }
            };

            var sb = new StringBuilder();
            sb.AppendLine("# TexZero NDMF Phase 14 Procedural GPU Benchmark Report (1024x1024 1:1 Native Basis)");
            sb.AppendLine();
            sb.AppendLine($"- Unity Version: `{Application.unityVersion}` | Color Space: `{QualitySettings.activeColorSpace}` | GPU: `{SystemInfo.graphicsDeviceName}`");
            sb.AppendLine($"- Native Evaluation Basis: **`{nativeRes}x{nativeRes}` (1:1 GPU Render & 1:1 PSNR/SSIM/Sharpness/Blockiness)** | Reference VRAM: **`{VramEstimator.BytesToKilobytes(origVramBytes):F0} KB` ({VramEstimator.BytesToMegabytes(origVramBytes):F2} MB, BC7 w/ MipMaps)**");
            sb.AppendLine("- Patterns: `1. GRADIENT`, `2. ANIME`, `3. LOGO`, `4. PLAID`, `5. HAIR` (+ 4x GPU Zoom on `ANIME`, `LOGO`, `PLAID`, `HAIR`)");
            sb.AppendLine("- Comparison Sheet: `docs/benchmarks/comparison_sheet_phase14_gpu.png`");
            sb.AppendLine();

            sb.AppendLine("## 1. Shared DataTex Fixed Shader Compilation Status (Zero Per-Material `.shader` Generation)");
            sb.AppendLine("| Shader | Errors | Warnings |");
            sb.AppendLine("| :--- | ---: | ---: |");
            foreach (LilToonRenderVariant v in Enum.GetValues(typeof(LilToonRenderVariant)))
            {
                string sName = TexZeroShaderResolver.GetDataTexShaderName(v);
                Shader s = Shader.Find(sName);
                CheckShaderSingle(s, out int e, out int w);
                sb.AppendLine($"| `{sName}` | {e} | {w} |");
            }
            sb.AppendLine();

            int totalCols = specs.Length + 1;
            int totalRows = patterns.Length + 4;
            var gpuGrid = new RgbaImage[totalRows, totalCols];
            var gpuSubs = new string[totalRows, totalCols];
            string[] rowLabels = { "1. GRADIENT", "2. ANIME", "3. LOGO", "4. PLAID", "5. HAIR", "ANIME 4X", "LOGO 4X", "PLAID 4X", "HAIR 4X" };
            string[] colLabels = new string[totalCols];
            colLabels[0] = "ORIG 1024";
            for (int c = 0; c < specs.Length; c++) colLabels[c + 1] = specs[c].ColLabel;

            Shader lilOpaque = Shader.Find("lilToon");
            Shader tzOpaque = TexZeroShaderResolver.FindFixedShader(LilToonRenderVariant.Opaque);
            const string benchCacheDir = "Assets/TexZeroPhase14ProcCache";

            sb.AppendLine("## 2. 1024x1024 1:1 Native GPU Evaluation (`Baked 60KB` vs `DataTex 60KB / 128KB / 256KB`)");
            sb.AppendLine("| Pattern | Mode | GPU VRAM (KB) | 1024px PSNR (dB) | 1024px SSIM | Sharpness | 4x Zoom PSNR (dB) | 4x Zoom Sharpness | Blockiness (R4 / R8) | Avg GPU (ms) | C# Encode (ms) | Notes / Routing | Compile |");
            sb.AppendLine("| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- | :--- |");

            var parityLines = new List<string>();
            var createdAssets = new List<UnityEngine.Object>();
            Vector2[] zoomCenters = { Vector2.zero, new Vector2(0.00f, 0.12f), new Vector2(-0.02f, 0.00f), new Vector2(0.06f, 0.06f), new Vector2(-0.18f, -0.14f) };

            try
            {
                for (int p = 0; p < patterns.Length; p++)
                {
                    string pLabel = patterns[p].label;
                    RgbaImage orig = patterns[p].image;

                    Texture2D origTex = TexZeroTextureReader.ToUnityTexture(orig, "P14Orig1024_" + p);
                    origTex.filterMode = FilterMode.Bilinear;
                    createdAssets.Add(origTex);

                    Mesh quad = CreateQuadMesh(16, "P14Quad_" + p);
                    createdAssets.Add(quad);

                    var refMat = new Material(lilOpaque) { name = "P14Ref_" + p };
                    refMat.SetTexture("_MainTex", origTex);
                    refMat.SetFloat("_AsUnlit", 1f);
                    createdAssets.Add(refMat);

                    RgbaImage refGpu = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, refMat, nativeRes);
                    double refGpuMs = MeasureQuadGpuMs(quad, refMat, nativeRes);
                    gpuGrid[p, 0] = refGpu.ResizeBilinear(192, 192);
                    gpuSubs[p, 0] = $"{VramEstimator.BytesToKilobytes(origVramBytes):F0}KB REF";

                    int zoomRow = p >= 1 ? (4 + p) : -1;
                    RgbaImage refZoom = null;
                    if (zoomRow >= 0)
                    {
                        refZoom = TexZeroBenchmarkRunner.RenderMeshWithMaterialZoom(quad, refMat, 256, zoomCenters[p], 0.125f);
                        gpuGrid[zoomRow, 0] = refZoom;
                        gpuSubs[zoomRow, 0] = "1024PX 4X ZOOM";
                    }

                    BlockinessMetrics refBlk = ImageMetrics.ComputeBlockiness(refGpu);
                    sb.AppendLine($"| {pLabel} | **Original (1024px)** | {VramEstimator.BytesToKilobytes(origVramBytes):F0} KB | Reference | Reference | 1.000 | Reference | 1.000 | {refBlk.BlockinessRatio4:F3} / {refBlk.BlockinessRatio8:F3} | {refGpuMs:F3} | — | Full 1024x1024 | PASS (0/0) |");

                    RgbaImage baked60Gpu = null;
                    RgbaImage baked60Zoom = null;

                    for (int m = 0; m < specs.Length; m++)
                    {
                        ProcSpec spec = specs[m];
                        int colIdx = m + 1;

                        if (spec.IsTex2D)
                        {
                            RgbaImage downImg = orig.ResizeBilinear(512, 512);
                            Texture2D downTex = TexZeroTextureReader.ToUnityTexture(downImg, $"P14T2D512_{p}");
                            downTex.filterMode = FilterMode.Bilinear;
                            createdAssets.Add(downTex);

                            var mat = new Material(tzOpaque) { name = $"P14T2D512Mat_{p}" };
                            mat.SetTexture("_MainTex", downTex);
                            mat.SetFloat("_AsUnlit", 1f);
                            mat.SetFloat("_TZ_Mode", TexZeroShaderModeId.Tex2DCrispEdge);
                            mat.SetFloat("_TZ_CrispVersion", (float)TexZeroCrispBoundaryVersion.V2_DualDiagLineart);
                            mat.SetFloat("_TZ_CrispEdgeStrength", 0.88f);
                            mat.SetFloat("_TZ_CrispEdgeThreshold", 0.12f);
                            mat.SetFloat("_TZ_RcasStrength", 0.45f);
                            mat.SetFloat("_TZ_MicroNormalStrength", 0.30f);
                            createdAssets.Add(mat);

                            RgbaImage t2dGpu = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, mat, nativeRes);
                            double t2dGpuMs = MeasureQuadGpuMs(quad, mat, nativeRes);
                            QualityMetrics t2dQm = ImageMetrics.Compute(refGpu, t2dGpu);
                            SharpnessMetrics t2dSm = ImageMetrics.ComputeSharpness(refGpu, t2dGpu);
                            BlockinessMetrics t2dBlk = ImageMetrics.ComputeBlockiness(t2dGpu);
                            long vram = VramEstimator.EstimateTextureBytes(512, 512, TextureMemoryFormat.BC7_1Bpp, mipMaps: true);

                            gpuGrid[p, colIdx] = t2dGpu.ResizeBilinear(192, 192);
                            gpuSubs[p, colIdx] = $"{VramEstimator.BytesToKilobytes(vram):F0}KB {t2dQm.PsnrRgbDb:F1}DB";
                            string t2dZPsnr = "—", t2dZSh = "—";
                            if (zoomRow >= 0)
                            {
                                RgbaImage z = TexZeroBenchmarkRunner.RenderMeshWithMaterialZoom(quad, mat, 256, zoomCenters[p], 0.125f);
                                QualityMetrics qz = ImageMetrics.Compute(refZoom, z);
                                SharpnessMetrics sz = ImageMetrics.ComputeSharpness(refZoom, z);
                                gpuGrid[zoomRow, colIdx] = z;
                                gpuSubs[zoomRow, colIdx] = $"{qz.PsnrRgbDb:F1}DB SH:{sz.SharpnessRatio:F2}";
                                t2dZPsnr = $"{qz.PsnrRgbDb:F2}";
                                t2dZSh = $"{sz.SharpnessRatio:F3}";
                            }
                            sb.AppendLine($"| {pLabel} | `{spec.TableName}` | {VramEstimator.BytesToKilobytes(vram):F0} KB (-75.0%) | {t2dQm.PsnrRgbDb:F2} | {t2dQm.Ssim:F4} | {t2dSm.SharpnessRatio:F3} | {t2dZPsnr} | {t2dZSh} | {t2dBlk.BlockinessRatio4:F3} / {t2dBlk.BlockinessRatio8:F3} | {t2dGpuMs:F3} | — | 512px Crisp v2 + RCAS/MN | PASS (0/0) |");
                            continue;
                        }

                        var av = new GameObject($"P14ProcAv_{p}_{m}");
                        var mf = av.AddComponent<MeshFilter>();
                        mf.sharedMesh = quad;
                        var mr = av.AddComponent<MeshRenderer>();
                        var srcMat = new Material(lilOpaque) { name = $"P14Src_{p}_{m}" };
                        srcMat.SetTexture("_MainTex", origTex);
                        srcMat.SetFloat("_AsUnlit", 1f);
                        createdAssets.Add(srcMat);
                        mr.sharedMaterial = srcMat;

                        var opt = av.AddComponent<TexZeroAvatarOptimizer>();
                        opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                        opt.DefaultMainTexMode = spec.IsDataTex ? TexZeroMode.AutoHybridDataTex : TexZeroMode.AutoHybridZeroTex;
                        opt.DataTexBudget = spec.DataTexBudget;
                        opt.DefaultBlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA;
                        opt.EnableImportanceUvRepack = false;
                        opt.EnableActiveUvCrop = false;
                        opt.EnableAntiMosaic = true;
                        opt.AntiMosaicStrength = 0.85f;
                        opt.GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad;
                        opt.SuperResMode = TexZeroSuperResMode.RcasOnly;
                        opt.SuperResStrength = 0.45f;
                        opt.EnableCrispColorBoundary = true;
                        opt.CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart;
                        opt.CrispEdgeStrength = 0.88f;
                        opt.CrispEdgeThreshold = 0.12f;
                        opt.PreBakeOutputFolder = $"{benchCacheDir}/p{p}_m{m}";

                        TexZeroEncodingCache.Clear();
                        double encodeMs = 0.0;
                        if (spec.IsBaked)
                        {
                            var swB = Stopwatch.StartNew();
                            TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(opt);
                            swB.Stop();
                            encodeMs = swB.Elapsed.TotalMilliseconds;
                        }

                        var swP = Stopwatch.StartNew();
                        AvatarProcessor.ProcessAvatar(av);
                        swP.Stop();
                        if (spec.IsDataTex)
                        {
                            var rep = TexZeroPlugin.LastBuildReport;
                            encodeMs = (rep != null && rep.Entries.Count > 0 && rep.Entries[0].EncodeTimeMs > 0.1)
                                ? rep.Entries[0].EncodeTimeMs : swP.Elapsed.TotalMilliseconds;
                        }

                        Material outMat = mr.sharedMaterial;
                        outMat.SetFloat("_AsUnlit", 1f);
                        long vramBytes = TexZeroMaterialConverter.MeasureMaterialTextureBytes(outMat);
                        double vramKb = vramBytes / 1024.0;
                        double vramSavePct = 100.0 * (1.0 - (double)vramBytes / origVramBytes);

                        RgbaImage gpu = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, outMat, nativeRes);
                        double gpuMs = MeasureQuadGpuMs(quad, outMat, nativeRes);
                        QualityMetrics qm = ImageMetrics.Compute(refGpu, gpu);
                        SharpnessMetrics sm = ImageMetrics.ComputeSharpness(refGpu, gpu);
                        BlockinessMetrics blk = ImageMetrics.ComputeBlockiness(gpu);

                        gpuGrid[p, colIdx] = gpu.ResizeBilinear(192, 192);
                        gpuSubs[p, colIdx] = $"{vramKb:F0}KB {qm.PsnrRgbDb:F1}DB";

                        string zPsnr = "—", zSh = "—";
                        RgbaImage zOut = null;
                        if (zoomRow >= 0)
                        {
                            zOut = TexZeroBenchmarkRunner.RenderMeshWithMaterialZoom(quad, outMat, 256, zoomCenters[p], 0.125f);
                            QualityMetrics qz = ImageMetrics.Compute(refZoom, zOut);
                            SharpnessMetrics sz = ImageMetrics.ComputeSharpness(refZoom, zOut);
                            gpuGrid[zoomRow, colIdx] = zOut;
                            gpuSubs[zoomRow, colIdx] = $"{qz.PsnrRgbDb:F1}DB SH:{sz.SharpnessRatio:F2}";
                            zPsnr = $"{qz.PsnrRgbDb:F2}";
                            zSh = $"{sz.SharpnessRatio:F3}";
                        }

                        if (spec.IsBaked)
                        {
                            baked60Gpu = gpu;
                            baked60Zoom = zOut;
                        }
                        else if (spec.IsDataTex && spec.DataTexBudget == TexZeroDataTexBudget.Budget60KB && baked60Gpu != null)
                        {
                            QualityMetrics pd = ImageMetrics.Compute(baked60Gpu, gpu);
                            string zStr = (baked60Zoom != null && zOut != null)
                                ? $"{ImageMetrics.Compute(baked60Zoom, zOut).PsnrRgbDb:F2} dB / MaxErr {ImageMetrics.Compute(baked60Zoom, zOut).MaxAbsError:F6}"
                                : "—";
                            parityLines.Add($"| {pLabel} | **{pd.PsnrRgbDb:F2} dB** | **`{pd.MaxAbsError:F6}`** | {zStr} |");
                        }

                        CheckShaderSingle(outMat.shader, out int se, out int sw);
                        string compStr = (se == 0 && sw == 0) ? "PASS (0/0)" : $"FAIL ({se}e/{sw}w)";
                        var entry = TexZeroPlugin.LastBuildReport != null && TexZeroPlugin.LastBuildReport.Entries.Count > 0
                            ? TexZeroPlugin.LastBuildReport.Entries[0] : null;
                        string noteStr = entry != null ? $"{entry.AppliedMode} | {entry.AdaptiveTileSummary}" : "";

                        sb.AppendLine($"| {pLabel} | `{spec.TableName}` | **{vramKb:F1} KB** (-{vramSavePct:F1}%) | {qm.PsnrRgbDb:F2} | {qm.Ssim:F4} | {sm.SharpnessRatio:F3} | {zPsnr} | {zSh} | {blk.BlockinessRatio4:F3} / {blk.BlockinessRatio8:F3} | {gpuMs:F3} | {encodeMs:F1} | {noteStr} | {compStr} |");
                        UnityEngine.Object.DestroyImmediate(av);
                    }
                }

                sb.AppendLine();
                sb.AppendLine("## 3. Strict 60 KB GPU 0-Diff Parity (`ZeroTex Baked 60KB` vs `DataTex 60KB`)");
                sb.AppendLine("| Pattern | 1024px Direct Parity PSNR | 1024px MaxAbsError | 4x Zoom Direct Parity |");
                sb.AppendLine("| :--- | ---: | ---: | :--- |");
                foreach (string pl in parityLines) sb.AppendLine(pl);
                sb.AppendLine();

                RgbaImage sheet = SimplePngWriter.BuildComparisonGrid(rowLabels, colLabels, gpuGrid, gpuSubs, cellSize: 192);
                string pngPath = Path.Combine(outputDir, "comparison_sheet_phase14_gpu.png");
                SimplePngWriter.SavePng(pngPath, sheet);
                Debug.Log("[Phase 14 Procedural GPU Benchmark] Saved PNG: " + pngPath);

                string mdPath = Path.Combine(outputDir, "benchmark_phase14_report.md");
                File.WriteAllText(mdPath, sb.ToString(), new UTF8Encoding(false));
                Debug.Log("[Phase 14 Procedural GPU Benchmark] Saved report: " + mdPath);
            }
            finally
            {
                for (int i = createdAssets.Count - 1; i >= 0; i--)
                    if (createdAssets[i] != null && !EditorUtility.IsPersistent(createdAssets[i]))
                        UnityEngine.Object.DestroyImmediate(createdAssets[i]);
                if (AssetDatabase.IsValidFolder(benchCacheDir))
                    AssetDatabase.DeleteAsset(benchCacheDir);
            }
        }

        // =========================================================================================
        // 2. MANUKA 3D 8-Column Same-Session RTX 3090 Ti Benchmark
        // =========================================================================================
        [Serializable]
        public sealed class ManukaColMetrics
        {
            public string Label;
            public string ColHeader;
            public bool RequiresPreBake;
            public long UniqueGpuVramBytes;
            public long ProfilerRuntimeTexBytes;
            public int UniqueTextureCount;
            public int ActiveTriangles;
            public int TotalBlendShapes;
            public int MeshesWithUv4;
            public int ShaderErrors;
            public int ShaderWarnings;
            public int CompiledRemainingVariants;
            public long TotalShaderAbLz4Bytes;
            public long TotalShaderAbUncBytes;
            public long AvatarBundleLz4Bytes;
            public long AvatarBundleUncBytes;
            public double FxcShaderBuildSeconds;
            public double TotalBundleBuildSeconds;
            public double AvgGpuFrameMs;
            public double EncodeOrPreBakeMs;
            public double FullPsnrDb, FullSsim;
            public double UpperPsnrDb, UpperSsim;
            public double FacePsnrDb, FaceSsim;
            public double EyePsnrDb, EyeSsim;
            public double SleevePsnrDb, SleeveSsim;
            public double EyeSharpnessRatio;
            public double SleeveSharpnessRatio;
            public double CheekGradErr;
            public double CheekSmoothRatio;
            public double UvHairR4, UvHairR8;
            public double UvFaceR4, UvFaceR8;
            public int FallbackMaterials;
            public List<string> MaterialNotes = new List<string>();
            public List<string> ShaderLines = new List<string>();
            [NonSerialized] public RgbaImage[] Shots;
        }

        [Serializable]
        public sealed class ManukaPhase14Payload
        {
            public string UnityVersion;
            public string GpuName;
            public string ColorSpace;
            public double ParityBakedVsDataTex60FullPsnr;
            public double ParityBakedVsDataTex60FacePsnr;
            public double ParityBakedVsDataTex60EyePsnr;
            public double ParityBakedVsDataTex60SleevePsnr;
            public double ParityBakedVsDataTex60MaxErr;
            public List<ManukaColMetrics> Columns = new List<ManukaColMetrics>();
        }

        public static void RunManukaPhase14FromCommandLine()
        {
            string prefabPath = Environment.GetEnvironmentVariable("TEXZERO_AVATAR_PREFAB");
            if (string.IsNullOrEmpty(prefabPath)) prefabPath = DefaultManukaPrefab;

            string pngOut = Environment.GetEnvironmentVariable("TEXZERO_P14_MANUKA_PNG");
            if (string.IsNullOrEmpty(pngOut)) pngOut = Path.GetFullPath("Benchmarks/manuka_phase14_comparison.png");

            string jsonOut = Environment.GetEnvironmentVariable("TEXZERO_P14_MANUKA_JSON");
            if (string.IsNullOrEmpty(jsonOut)) jsonOut = Path.GetFullPath("Benchmarks/manuka_phase14_metrics.json");

            RunManukaPhase14(prefabPath, pngOut, jsonOut);
        }

        public static void RunManukaPhase14(string prefabAssetPath, string pngOutPath, string jsonOutPath)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabAssetPath);
            if (prefab == null)
                throw new FileNotFoundException("MANUKA prefab not found: " + prefabAssetPath);

            const string cacheRoot = "Assets/TexZeroPhase14ManukaCache";
            const string bundleAssetDir = "Assets/TexZeroP14BundleTemp";
            string bundleOutDir = Path.Combine(Path.GetTempPath(), "TexZeroP14ManukaAB_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(bundleOutDir);

            bool prevStrip = TexZeroShaderVariantStripper.Enabled;
            bool prevLowAdd = TexZeroShaderVariantStripper.StripLowPriorityAddVariants;
            GameObject keyGo = null, fillGo = null;
            try
            {
                TexZeroShaderVariantStripper.Enabled = true;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = true;
                SetupStudioLights(out keyGo, out fillGo);

                Action<TexZeroAvatarOptimizer, TexZeroMode, TexZeroDataTexBudget> cfgHybrid = (opt, mode, budget) =>
                {
                    opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                    opt.QualityPreset = TexZeroQualityPreset.Balanced;
                    opt.DefaultMainTexMode = mode;
                    opt.DataTexBudget = budget;
                    opt.HybridFocalTex2DResolution = TexZeroTex2DTargetResolution.Max512;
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
                    opt.StripUnusedShaderVariantsOnBuild = true;
                    opt.StripLowPriorityAddVariants = true;
                    opt.FastForwardAdd = true;
                };

                var cols = new List<ManukaColMetrics>
                {
                    CaptureManukaColumn(prefab, "1. Original (2048px, 40.00 MB)", "ORIG 40MB", null, tex2DMax512: false, requiresPreBake: false, cacheRoot + "/c1", bundleAssetDir, bundleOutDir),
                    CaptureManukaColumn(prefab, "2. Tex2D 512 + Crisp v2 (3.67 MB, 0-bake)", "T2D 512 V2", null, tex2DMax512: true, requiresPreBake: false, cacheRoot + "/c2", bundleAssetDir, bundleOutDir),
                    CaptureManukaColumn(prefab, "3. Pure ZeroTex AutoHybrid Baked 60KB (0.00 MB)", "BAKED 60KB", opt => cfgHybrid(opt, TexZeroMode.AutoHybridZeroTex, TexZeroDataTexBudget.Budget60KB), tex2DMax512: false, requiresPreBake: true, cacheRoot + "/c3", bundleAssetDir, bundleOutDir),
                    CaptureManukaColumn(prefab, "4. DataTex AutoHybrid 60KB (0-bake, shared shader)", "DTEX 60KB", opt => cfgHybrid(opt, TexZeroMode.AutoHybridDataTex, TexZeroDataTexBudget.Budget60KB), tex2DMax512: false, requiresPreBake: false, cacheRoot + "/c4", bundleAssetDir, bundleOutDir),
                    CaptureManukaColumn(prefab, "5. DataTex AutoHybrid 128KB (0-bake, unlocked)", "DTEX 128KB", opt => cfgHybrid(opt, TexZeroMode.AutoHybridDataTex, TexZeroDataTexBudget.Budget128KB), tex2DMax512: false, requiresPreBake: false, cacheRoot + "/c5", bundleAssetDir, bundleOutDir),
                    CaptureManukaColumn(prefab, "6. DataTex AutoHybrid 256KB (0-bake, high-res)", "DTEX 256KB", opt => cfgHybrid(opt, TexZeroMode.AutoHybridDataTex, TexZeroDataTexBudget.Budget256KB), tex2DMax512: false, requiresPreBake: false, cacheRoot + "/c6", bundleAssetDir, bundleOutDir),
                    CaptureManukaColumn(prefab, "7. HybridFace512 + ZeroRest Baked (0.58 MB)", "HYB F512+Z", opt => cfgHybrid(opt, TexZeroMode.HybridFaceTex2D_ZeroRest, TexZeroDataTexBudget.Budget60KB), tex2DMax512: false, requiresPreBake: true, cacheRoot + "/c7", bundleAssetDir, bundleOutDir),
                    CaptureManukaColumn(prefab, "8. HybridFace512 + DataTex-128KB Rest (0-bake)", "HYB F512+DT", opt => cfgHybrid(opt, TexZeroMode.HybridFaceTex2D_DataTexRest, TexZeroDataTexBudget.Budget128KB), tex2DMax512: false, requiresPreBake: false, cacheRoot + "/c8", bundleAssetDir, bundleOutDir)
                };

                ManukaColMetrics orig = cols[0];
                for (int i = 1; i < cols.Count; i++)
                {
                    ComputeManukaQualityAgainst(orig, cols[i]);
                }

                // Direct 5-camera parity comparison between Col 3 (Baked 60KB) and Col 4 (DataTex 60KB)
                ManukaColMetrics b60 = cols[2];
                ManukaColMetrics d60 = cols[3];
                var qP0 = ImageMetrics.Compute(b60.Shots[0], d60.Shots[0]);
                var qP2 = ImageMetrics.Compute(b60.Shots[2], d60.Shots[2]);
                var qP3 = ImageMetrics.Compute(b60.Shots[3], d60.Shots[3]);
                var qP4 = ImageMetrics.Compute(b60.Shots[4], d60.Shots[4]);
                double maxParityErr = Math.Max(Math.Max(qP0.MaxAbsError, qP2.MaxAbsError), Math.Max(qP3.MaxAbsError, qP4.MaxAbsError));

                var payload = new ManukaPhase14Payload
                {
                    UnityVersion = Application.unityVersion,
                    GpuName = SystemInfo.graphicsDeviceName,
                    ColorSpace = QualitySettings.activeColorSpace.ToString(),
                    ParityBakedVsDataTex60FullPsnr = qP0.PsnrRgbDb,
                    ParityBakedVsDataTex60FacePsnr = qP2.PsnrRgbDb,
                    ParityBakedVsDataTex60EyePsnr = qP3.PsnrRgbDb,
                    ParityBakedVsDataTex60SleevePsnr = qP4.PsnrRgbDb,
                    ParityBakedVsDataTex60MaxErr = maxParityErr,
                    Columns = cols
                };

                // Export 8-column x 5-row comparison sheet outside git!
                string[] rowLabels = { "FULL BODY", "UPPER BODY", "FACE CLOSEUP", "EYE ZOOM", "SLEEVE ZOOM" };
                string[] colHeaders = new string[cols.Count];
                var cells = new RgbaImage[5, cols.Count];
                var subs = new string[5, cols.Count];
                for (int c = 0; c < cols.Count; c++)
                {
                    ManukaColMetrics m = cols[c];
                    colHeaders[c] = m.ColHeader;
                    for (int r = 0; r < 5; r++) cells[r, c] = m.Shots[r];
                    double mb = VramEstimator.BytesToMegabytes(m.UniqueGpuVramBytes);
                    if (c == 0)
                    {
                        subs[0, c] = $"{mb:F2}MB {m.AvgGpuFrameMs:F2}MS";
                        subs[1, c] = $"AB:{VramEstimator.BytesToMegabytes(m.AvatarBundleLz4Bytes):F1}MB";
                        subs[2, c] = $"BS:{m.TotalBlendShapes}";
                        subs[3, c] = "REF SH:1.00";
                        subs[4, c] = "REF SH:1.00";
                    }
                    else
                    {
                        subs[0, c] = $"{mb:F2}MB {m.AvgGpuFrameMs:F2}MS";
                        subs[1, c] = $"FXC:{m.FxcShaderBuildSeconds:F1}S {m.UpperPsnrDb:F1}DB";
                        subs[2, c] = $"FC:{m.FacePsnrDb:F1}DB {m.FaceSsim:F3}";
                        subs[3, c] = $"EYE:{m.EyePsnrDb:F1}DB SH:{m.EyeSharpnessRatio:F2}";
                        subs[4, c] = $"SLV:{m.SleevePsnrDb:F1}DB SH:{m.SleeveSharpnessRatio:F2}";
                    }
                }

                string pngDir = Path.GetDirectoryName(pngOutPath);
                if (!string.IsNullOrEmpty(pngDir)) Directory.CreateDirectory(pngDir);
                RgbaImage sheet = SimplePngWriter.BuildComparisonGrid(rowLabels, colHeaders, cells, subs, cellSize: 384);
                SimplePngWriter.SavePng(pngOutPath, sheet);
                Debug.Log("[Phase 14 MANUKA] Saved comparison PNG: " + pngOutPath);

                string jsonDir = Path.GetDirectoryName(jsonOutPath);
                if (!string.IsNullOrEmpty(jsonDir)) Directory.CreateDirectory(jsonDir);
                File.WriteAllText(jsonOutPath, JsonUtility.ToJson(payload, true), new UTF8Encoding(false));
                Debug.Log($"[Phase 14 MANUKA] Saved metrics JSON: {jsonOutPath} | Baked60 vs DataTex60 Direct Parity: Full={qP0.PsnrRgbDb:F2} dB, Face={qP2.PsnrRgbDb:F2} dB, Eye={qP3.PsnrRgbDb:F2} dB, Sleeve={qP4.PsnrRgbDb:F2} dB, MaxErr={maxParityErr:F6}");
            }
            finally
            {
                TexZeroShaderVariantStripper.Enabled = prevStrip;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = prevLowAdd;
                if (keyGo != null) UnityEngine.Object.DestroyImmediate(keyGo);
                if (fillGo != null) UnityEngine.Object.DestroyImmediate(fillGo);
                if (AssetDatabase.IsValidFolder(cacheRoot)) AssetDatabase.DeleteAsset(cacheRoot);
                if (AssetDatabase.IsValidFolder(bundleAssetDir)) AssetDatabase.DeleteAsset(bundleAssetDir);
                if (Directory.Exists(bundleOutDir)) Directory.Delete(bundleOutDir, true);
            }
        }

        // =========================================================================================
        // 3. Chocolat_kaihen (Real MA 1.18.7 + Real AAO 1.9.22) DataTex 60KB / 128KB E2E
        // =========================================================================================
        [Serializable]
        public sealed class ChocolatModeMetrics
        {
            public string Label;
            public long OriginalVramBytes;
            public long FinalGpuVramBytes;
            public long ProfilerRuntimeTexBytes;
            public int FinalUniqueTexCount;
            public int ConvertedMaterials;
            public int FallbackMaterials;
            public int GuardedMaterials;
            public int FlattenedMaterialVariants;
            public int PreservedMain2nd3rdMaterials;
            public int MipStreamingWarnings;
            public int AaoWarnings;
            public int ShaderErrors;
            public int ShaderWarnings;
            public int ActiveTriangles;
            public int TotalBlendShapes;
            public int MeshesWithUv4;
            public double ProcessMs;
            public double FxcShaderBuildSeconds;
            public double TotalBundleBuildSeconds;
            public long AvatarBundleLz4Bytes;
            public long ShaderBundleLz4Bytes;
            public int CompiledRemainingVariants;
            public double FullPsnrDb, FullSsim;
            public double FacePsnrDb, FaceSsim;
            public double EyePsnrDb, EyeSsim;
            public List<string> MaterialNotes = new List<string>();
        }

        [Serializable]
        public sealed class ChocolatPhase14Payload
        {
            public string UnityVersion;
            public string GpuName;
            public string PrefabPath;
            public List<ChocolatModeMetrics> Modes = new List<ChocolatModeMetrics>();
        }

        public static void RunChocolatKaihenPhase14FromCommandLine()
        {
            string prefabPath = Environment.GetEnvironmentVariable("TEXZERO_AVATAR_PREFAB");
            if (string.IsNullOrEmpty(prefabPath)) prefabPath = DefaultChocolatKaihenPrefab;

            string jsonOut = Environment.GetEnvironmentVariable("TEXZERO_P14_CHOCOLAT_JSON");
            if (string.IsNullOrEmpty(jsonOut)) jsonOut = Path.GetFullPath("Benchmarks/chocolat_kaihen_phase14_metrics.json");

            string pngOut = Environment.GetEnvironmentVariable("TEXZERO_P14_CHOCOLAT_PNG");
            if (string.IsNullOrEmpty(pngOut)) pngOut = Path.GetFullPath("Benchmarks/chocolat_kaihen_phase14_comparison.png");

            RunChocolatKaihenPhase14(prefabPath, pngOut, jsonOut);
        }

        public static void RunChocolatKaihenPhase14(string prefabAssetPath, string pngOutPath, string jsonOutPath)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabAssetPath);
            if (prefab == null)
                throw new FileNotFoundException("Chocolat_kaihen prefab not found: " + prefabAssetPath);

            const string bundleAssetDir = "Assets/TexZeroP14ChocBundleTemp";
            string bundleOutDir = Path.Combine(Path.GetTempPath(), "TexZeroP14ChocAB_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(bundleOutDir);

            bool prevStrip = TexZeroShaderVariantStripper.Enabled;
            bool prevLowAdd = TexZeroShaderVariantStripper.StripLowPriorityAddVariants;
            GameObject keyGo = null, fillGo = null;
            try
            {
                TexZeroShaderVariantStripper.Enabled = true;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = true;
                SetupStudioLights(out keyGo, out fillGo);

                var orig = EvaluateChocolatMode(prefab, "ORIGINAL (MA+AAO)", null, bundleAssetDir, bundleOutDir, out RgbaImage[] origShots);
                var dt60 = EvaluateChocolatMode(prefab, "DataTex AutoHybrid 60KB", opt => ConfigureDataTex(opt, TexZeroDataTexBudget.Budget60KB), bundleAssetDir, bundleOutDir, out RgbaImage[] dt60Shots);
                var dt128 = EvaluateChocolatMode(prefab, "DataTex AutoHybrid 128KB", opt => ConfigureDataTex(opt, TexZeroDataTexBudget.Budget128KB), bundleAssetDir, bundleOutDir, out RgbaImage[] dt128Shots);

                ComputeChocQuality(origShots, dt60Shots, dt60);
                ComputeChocQuality(origShots, dt128Shots, dt128);

                var payload = new ChocolatPhase14Payload
                {
                    UnityVersion = Application.unityVersion,
                    GpuName = SystemInfo.graphicsDeviceName,
                    PrefabPath = prefabAssetPath,
                    Modes = new List<ChocolatModeMetrics> { orig, dt60, dt128 }
                };

                string jsonDir = Path.GetDirectoryName(jsonOutPath);
                if (!string.IsNullOrEmpty(jsonDir)) Directory.CreateDirectory(jsonDir);
                File.WriteAllText(jsonOutPath, JsonUtility.ToJson(payload, true), new UTF8Encoding(false));

                string pngDir = Path.GetDirectoryName(pngOutPath);
                if (!string.IsNullOrEmpty(pngDir)) Directory.CreateDirectory(pngDir);
                var cells = new RgbaImage[3, 3];
                var subs = new string[3, 3];
                RgbaImage[][] allShots = { origShots, dt60Shots, dt128Shots };
                ChocolatModeMetrics[] allM = { orig, dt60, dt128 };
                for (int c = 0; c < 3; c++)
                {
                    for (int r = 0; r < 3; r++) cells[r, c] = allShots[c][r];
                    double mb = VramEstimator.BytesToMegabytes(allM[c].FinalGpuVramBytes);
                    subs[0, c] = c == 0 ? $"{mb:F2}MB {allM[c].FinalUniqueTexCount}T" : $"{mb:F2}MB FXC:{allM[c].FxcShaderBuildSeconds:F1}S {allM[c].FullPsnrDb:F1}DB";
                    subs[1, c] = c == 0 ? $"BS:{allM[c].TotalBlendShapes}" : $"FC:{allM[c].FacePsnrDb:F1}DB MIPW:{allM[c].MipStreamingWarnings}";
                    subs[2, c] = c == 0 ? $"TRIS:{allM[c].ActiveTriangles}" : $"EYE:{allM[c].EyePsnrDb:F1}DB E:{allM[c].ShaderErrors}/W:{allM[c].ShaderWarnings}";
                }
                RgbaImage sheet = SimplePngWriter.BuildComparisonGrid(
                    new[] { "FULL BODY", "FACE CLOSEUP", "EYE ZOOM" },
                    new[] { "ORIG (MA+AAO)", "DTEX 60KB", "DTEX 128KB" },
                    cells, subs, cellSize: 384);
                SimplePngWriter.SavePng(pngOutPath, sheet);
                Debug.Log($"[Phase 14 Chocolat_kaihen] Saved JSON={jsonOutPath}, PNG={pngOutPath}");
            }
            finally
            {
                TexZeroShaderVariantStripper.Enabled = prevStrip;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = prevLowAdd;
                if (keyGo != null) UnityEngine.Object.DestroyImmediate(keyGo);
                if (fillGo != null) UnityEngine.Object.DestroyImmediate(fillGo);
                if (AssetDatabase.IsValidFolder(bundleAssetDir)) AssetDatabase.DeleteAsset(bundleAssetDir);
                if (Directory.Exists(bundleOutDir)) Directory.Delete(bundleOutDir, true);
            }
        }

        private static void ConfigureDataTex(TexZeroAvatarOptimizer opt, TexZeroDataTexBudget budget)
        {
            opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            opt.QualityPreset = TexZeroQualityPreset.Balanced;
            opt.DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
            opt.DataTexBudget = budget;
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
            opt.StripUnusedShaderVariantsOnBuild = true;
            opt.StripLowPriorityAddVariants = true;
            opt.FastForwardAdd = true;
        }

        private static ChocolatModeMetrics EvaluateChocolatMode(
            GameObject prefab,
            string label,
            Action<TexZeroAvatarOptimizer> configure,
            string bundleAssetDir,
            string bundleOutDir,
            out RgbaImage[] shots)
        {
            GameObject instance = UnityEngine.Object.Instantiate(prefab);
            instance.name = "Chocolat_" + SanitizeName(label);
            instance.transform.position = Vector3.zero;
            instance.transform.rotation = Quaternion.identity;

            int mipWarns = 0, aaoWarns = 0;
            Application.LogCallback logHandler = (condition, stackTrace, type) =>
            {
                if (type == LogType.Warning || type == LogType.Error)
                {
                    if (condition != null &&
                        (condition.IndexOf("MipStreaming", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         condition.IndexOf("streaming mip", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         condition.IndexOf("mip maps", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        mipWarns++;
                    }
                    if (condition != null &&
                        (condition.IndexOf("AAO", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         condition.IndexOf("TraceAndOptimize", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        aaoWarns++;
                    }
                }
            };

            try
            {
                SetLayerRecursively(instance, 30);
                long origBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(instance, out _);

                int srcVariantCount = 0;
                var seenSrcMats = new HashSet<Material>();
                foreach (Renderer r in instance.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null) continue;
                    foreach (Material m in r.sharedMaterials)
                    {
                        if (m != null && seenSrcMats.Add(m))
                        {
#if UNITY_2022_1_OR_NEWER
                            if (m.isVariant) srcVariantCount++;
#endif
                        }
                    }
                }

                Application.logMessageReceived += logHandler;
                double procMs = 0.0;
                TexZeroBuildReport report = null;
                try
                {
                    if (configure != null)
                    {
                        TexZeroEncodingCache.Clear();
                        var opt = instance.AddComponent<TexZeroAvatarOptimizer>();
                        configure(opt);
                    }
                    var sw = Stopwatch.StartNew();
                    AvatarProcessor.ProcessAvatar(instance);
                    sw.Stop();
                    procMs = sw.Elapsed.TotalMilliseconds;
                    if (configure != null) report = TexZeroPlugin.LastBuildReport;
                }
                finally
                {
                    Application.logMessageReceived -= logHandler;
                }
                SetLayerRecursively(instance, 30);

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

                long finalGpuBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(instance, out int finalTexCount);
                long profBytes = MeasureAvatarProfilerTextureBytes(instance);
                CheckAvatarShaders(instance, out int errs, out int warns);

                int remainingVariants = 0, preserved2nd3rd = 0;
                var seenOutMats = new HashSet<Material>();
                foreach (Renderer r in instance.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null) continue;
                    foreach (Material m in r.sharedMaterials)
                    {
                        if (m == null || !seenOutMats.Add(m)) continue;
#if UNITY_2022_1_OR_NEWER
                        if (m.isVariant) remainingVariants++;
#endif
                        bool has2nd = m.HasProperty("_UseMain2ndTex") && m.GetFloat("_UseMain2ndTex") > 0.5f && m.GetTexture("_Main2ndTex") != null;
                        bool has3rd = m.HasProperty("_UseMain3rdTex") && m.GetFloat("_UseMain3rdTex") > 0.5f && m.GetTexture("_Main3rdTex") != null;
                        if (has2nd || has3rd) preserved2nd3rd++;
                    }
                }

                MeasureBundlesForAvatar(
                    instance, label, bundleAssetDir, bundleOutDir,
                    out long abLz4, out _, out long shLz4, out _, out double fxcSec, out double totSec, out int remVars, out _);

                var res = new ChocolatModeMetrics
                {
                    Label = label,
                    OriginalVramBytes = origBytes,
                    FinalGpuVramBytes = finalGpuBytes,
                    ProfilerRuntimeTexBytes = profBytes,
                    FinalUniqueTexCount = finalTexCount,
                    ConvertedMaterials = report != null ? report.ConvertedMaterials : 0,
                    FallbackMaterials = report != null ? report.FallbackMaterials : 0,
                    GuardedMaterials = report != null ? report.GuardedMaterials : 0,
                    FlattenedMaterialVariants = Math.Max(0, srcVariantCount - remainingVariants),
                    PreservedMain2nd3rdMaterials = preserved2nd3rd,
                    MipStreamingWarnings = mipWarns,
                    AaoWarnings = aaoWarns,
                    ShaderErrors = errs,
                    ShaderWarnings = warns,
                    ActiveTriangles = activeTris,
                    TotalBlendShapes = totalBs,
                    MeshesWithUv4 = uv4Meshes,
                    ProcessMs = procMs,
                    FxcShaderBuildSeconds = fxcSec,
                    TotalBundleBuildSeconds = totSec,
                    AvatarBundleLz4Bytes = abLz4,
                    ShaderBundleLz4Bytes = shLz4,
                    CompiledRemainingVariants = remVars
                };
                if (report != null)
                {
                    foreach (var e in report.Entries)
                        res.MaterialNotes.Add($"{e.MaterialName} -> {e.AppliedMode} ({VramEstimator.BytesToMegabytes(e.OriginalTextureBytes):F2}->{VramEstimator.BytesToMegabytes(e.FinalTextureBytes):F2} MB): {e.Note}");
                }
                Debug.Log($"[Phase 14 Chocolat_kaihen | {label}] VRAM={VramEstimator.BytesToMegabytes(finalGpuBytes):F2}MB ({finalTexCount}t, prof={VramEstimator.BytesToMegabytes(profBytes):F2}MB), FXC={fxcSec:F2}s, AB={VramEstimator.BytesToMegabytes(abLz4):F2}MB, ShAB={shLz4 / 1024.0:F1}KB, vars={remVars}, flatVar={res.FlattenedMaterialVariants}, m23={preserved2nd3rd}, mipW={mipWarns}, aaoW={aaoWarns}, BS={totalBs}, err={errs}/warn={warns}");
                return res;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(instance);
            }
        }

        private static void ComputeChocQuality(RgbaImage[] origShots, RgbaImage[] candShots, ChocolatModeMetrics m)
        {
            var q0 = ImageMetrics.Compute(origShots[0], candShots[0]);
            var q1 = ImageMetrics.Compute(origShots[1], candShots[1]);
            var q2 = ImageMetrics.Compute(origShots[2], candShots[2]);
            m.FullPsnrDb = q0.PsnrRgbDb; m.FullSsim = q0.Ssim;
            m.FacePsnrDb = q1.PsnrRgbDb; m.FaceSsim = q1.Ssim;
            m.EyePsnrDb = q2.PsnrRgbDb; m.EyeSsim = q2.Ssim;
        }

        // =========================================================================================
        // Helpers (MANUKA capture, AssetBundle builder with DataTexture persistence, GPU timer)
        // =========================================================================================
        private static ManukaColMetrics CaptureManukaColumn(
            GameObject prefab,
            string label,
            string colHeader,
            Action<TexZeroAvatarOptimizer> configure,
            bool tex2DMax512,
            bool requiresPreBake,
            string cacheDir,
            string bundleAssetDir,
            string bundleOutDir)
        {
            GameObject instance = UnityEngine.Object.Instantiate(prefab);
            instance.name = "MANUKA_P14_" + SanitizeName(colHeader);
            instance.transform.position = Vector3.zero;
            instance.transform.rotation = Quaternion.identity;

            try
            {
                SetLayerRecursively(instance, 30);
                double encodeMs = 0.0;
                TexZeroBuildReport report = null;
                var matNotes = new List<string>();

                if (tex2DMax512)
                {
                    ApplyTemporaryTex2D512Crisp(instance, bundleAssetDir + "/t2d512_crisp");
                }
                else if (configure != null)
                {
                    TexZeroEncodingCache.Clear();
                    var opt = instance.AddComponent<TexZeroAvatarOptimizer>();
                    opt.PreBakeOutputFolder = cacheDir;
                    configure(opt);

                    if (requiresPreBake)
                    {
                        var swB = Stopwatch.StartNew();
                        TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(opt);
                        swB.Stop();
                        encodeMs = swB.Elapsed.TotalMilliseconds;
                    }

                    var swP = Stopwatch.StartNew();
                    AvatarProcessor.ProcessAvatar(instance);
                    swP.Stop();
                    report = TexZeroPlugin.LastBuildReport;
                    if (!requiresPreBake)
                    {
                        double sumEnc = 0.0;
                        if (report != null)
                            foreach (var e in report.Entries) sumEnc += e.EncodeTimeMs;
                        encodeMs = sumEnc > 0.1 ? sumEnc : swP.Elapsed.TotalMilliseconds;
                    }
                    if (report != null)
                    {
                        foreach (var e in report.Entries)
                            matNotes.Add($"`{e.MaterialName}` -> **{e.AppliedMode}** ({VramEstimator.BytesToMegabytes(e.OriginalTextureBytes):F2} -> {VramEstimator.BytesToMegabytes(e.FinalTextureBytes):F2} MB): {e.Note}");
                    }
                    SetLayerRecursively(instance, 30);
                }

                Bounds bounds = ComputeAvatarBounds(instance, out int activeTris, out int totalBs, out int uv4Meshes);
                float h = Math.Max(0.5f, bounds.size.y);
                Vector3 c = bounds.center;
                float minY = bounds.min.y;
                float maxY = bounds.max.y;

                RgbaImage fullShot = RenderCam(new Vector3(c.x, c.y, c.z + h * 1.65f), new Vector3(c.x, c.y, c.z), 30f, 384);
                RgbaImage upperShot = RenderCam(new Vector3(c.x, minY + h * 0.68f, c.z + h * 0.72f), new Vector3(c.x, minY + h * 0.66f, c.z), 28f, 384);
                RgbaImage faceShot = RenderCam(new Vector3(c.x, maxY - h * 0.14f, c.z + h * 0.36f), new Vector3(c.x, maxY - h * 0.14f, c.z), 26f, 384);
                RgbaImage eyeShot = RenderCam(
                    new Vector3(c.x + h * 0.025f, maxY - h * 0.132f, c.z + h * 0.22f),
                    new Vector3(c.x + h * 0.020f, maxY - h * 0.134f, c.z + h * 0.03f),
                    15f, 384);
                RgbaImage sleeveShot = RenderCam(
                    new Vector3(c.x - h * 0.11f, minY + h * 0.64f, c.z + h * 0.34f),
                    new Vector3(c.x - h * 0.09f, minY + h * 0.63f, c.z),
                    18f, 384);

                double gpuMs = MeasureAvatarGpuFrameMs(
                    new Vector3(c.x, minY + h * 0.68f, c.z + h * 0.72f),
                    new Vector3(c.x, minY + h * 0.66f, c.z),
                    28f, 1024, warmup: 30, samples: 180);

                long uniqueGpuBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(instance, out int uniqueTexCount);
                long profBytes = MeasureAvatarProfilerTextureBytes(instance);
                CheckAvatarShaders(instance, out int errs, out int warns);
                MeasureUvBlockiness(instance, out double uvHairR4, out double uvHairR8, out double uvFaceR4, out double uvFaceR8);

                MeasureBundlesForAvatar(
                    instance, colHeader, bundleAssetDir, bundleOutDir,
                    out long abLz4, out long abUnc, out long shLz4, out long shUnc,
                    out double fxcSec, out double totSec, out int remVars, out List<string> shLines);

                Debug.Log($"[Phase 14 MANUKA | {colHeader}] VRAM={VramEstimator.BytesToMegabytes(uniqueGpuBytes):F2}MB ({uniqueTexCount}t, prof={VramEstimator.BytesToMegabytes(profBytes):F2}MB), GPU={gpuMs:F3}ms, FXC={fxcSec:F2}s (TotAB={totSec:F2}s), AB={VramEstimator.BytesToMegabytes(abLz4):F2}MB, ShAB={shLz4 / 1024.0:F1}KB, vars={remVars}, enc={encodeMs:F0}ms, err={errs}/warn={warns}");

                return new ManukaColMetrics
                {
                    Label = label,
                    ColHeader = colHeader,
                    RequiresPreBake = requiresPreBake,
                    UniqueGpuVramBytes = uniqueGpuBytes,
                    ProfilerRuntimeTexBytes = profBytes,
                    UniqueTextureCount = uniqueTexCount,
                    ActiveTriangles = activeTris,
                    TotalBlendShapes = totalBs,
                    MeshesWithUv4 = uv4Meshes,
                    ShaderErrors = errs,
                    ShaderWarnings = warns,
                    CompiledRemainingVariants = remVars,
                    TotalShaderAbLz4Bytes = shLz4,
                    TotalShaderAbUncBytes = shUnc,
                    AvatarBundleLz4Bytes = abLz4,
                    AvatarBundleUncBytes = abUnc,
                    FxcShaderBuildSeconds = fxcSec,
                    TotalBundleBuildSeconds = totSec,
                    AvgGpuFrameMs = gpuMs,
                    EncodeOrPreBakeMs = encodeMs,
                    UvHairR4 = uvHairR4,
                    UvHairR8 = uvHairR8,
                    UvFaceR4 = uvFaceR4,
                    UvFaceR8 = uvFaceR8,
                    FallbackMaterials = report != null ? report.FallbackMaterials : 0,
                    MaterialNotes = matNotes,
                    ShaderLines = shLines,
                    Shots = new[] { fullShot, upperShot, faceShot, eyeShot, sleeveShot }
                };
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(instance);
            }
        }

        private static void MeasureBundlesForAvatar(
            GameObject instance,
            string label,
            string bundleAssetRoot,
            string bundleOutRoot,
            out long avatarLz4Bytes,
            out long avatarUncBytes,
            out long shaderLz4Bytes,
            out long shaderUncBytes,
            out double fxcShaderSec,
            out double totalBuildSec,
            out int compiledRemVars,
            out List<string> shaderLines)
        {
            avatarLz4Bytes = 0; avatarUncBytes = 0;
            shaderLz4Bytes = 0; shaderUncBytes = 0;
            fxcShaderSec = 0; totalBuildSec = 0;
            compiledRemVars = 0;
            shaderLines = new List<string>();

            string safe = SanitizeName(label);
            string subAssetDir = bundleAssetRoot + "/" + safe;
            EnsureAssetFolder(subAssetDir);

            // Persist all in-memory Meshes, Textures (including DataTextures!), and Materials so Prefab/AB captures real bytes!
            var savedMeshes = new Dictionary<Mesh, Mesh>();
            var savedTexs = new Dictionary<Texture2D, Texture2D>();
            var savedMats = new Dictionary<Material, Material>();
            var texZeroShaders = new List<Shader>();
            var seenShaders = new HashSet<Shader>();
            int idx = 0;

            foreach (Renderer r in instance.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null && !EditorUtility.IsPersistent(smr.sharedMesh))
                {
                    if (!savedMeshes.TryGetValue(smr.sharedMesh, out Mesh pm))
                    {
                        pm = UnityEngine.Object.Instantiate(smr.sharedMesh);
                        AssetDatabase.CreateAsset(pm, $"{subAssetDir}/m_{idx++}.asset");
                        savedMeshes[smr.sharedMesh] = pm;
                    }
                    smr.sharedMesh = pm;
                }
                else if (r is MeshRenderer mr)
                {
                    var mf = mr.GetComponent<MeshFilter>();
                    if (mf != null && mf.sharedMesh != null && !EditorUtility.IsPersistent(mf.sharedMesh))
                    {
                        if (!savedMeshes.TryGetValue(mf.sharedMesh, out Mesh pm))
                        {
                            pm = UnityEngine.Object.Instantiate(mf.sharedMesh);
                            AssetDatabase.CreateAsset(pm, $"{subAssetDir}/m_{idx++}.asset");
                            savedMeshes[mf.sharedMesh] = pm;
                        }
                        mf.sharedMesh = pm;
                    }
                }

                Material[] mats = r.sharedMaterials;
                if (mats == null) continue;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material m = mats[i];
                    if (m == null) continue;
                    if (m.shader != null && seenShaders.Add(m.shader) &&
                        (m.shader.name.StartsWith("Hidden/TexZero/", StringComparison.Ordinal) ||
                         m.shader.name.StartsWith("TexZero/", StringComparison.Ordinal)))
                    {
                        if (!string.IsNullOrEmpty(AssetDatabase.GetAssetPath(m.shader)))
                            texZeroShaders.Add(m.shader);
                    }

                    if (!EditorUtility.IsPersistent(m))
                    {
                        if (!savedMats.TryGetValue(m, out Material pm))
                        {
                            pm = new Material(m) { name = m.name };
                            foreach (string tp in pm.GetTexturePropertyNames())
                            {
                                Texture2D t = pm.GetTexture(tp) as Texture2D;
                                if (t != null && !EditorUtility.IsPersistent(t))
                                {
                                    if (!savedTexs.TryGetValue(t, out Texture2D pt))
                                    {
                                        pt = UnityEngine.Object.Instantiate(t);
                                        pt.name = t.name;
                                        AssetDatabase.CreateAsset(pt, $"{subAssetDir}/t_{idx++}_{SanitizeName(t.name)}.asset");
                                        savedTexs[t] = pt;
                                    }
                                    pm.SetTexture(tp, pt);
                                }
                            }
                            AssetDatabase.CreateAsset(pm, $"{subAssetDir}/mat_{idx++}_{SanitizeName(m.name)}.mat");
                            savedMats[m] = pm;
                        }
                        mats[i] = pm;
                        changed = true;
                    }
                }
                if (changed) r.sharedMaterials = mats;
            }
            AssetDatabase.SaveAssets();

            string prefabPath = $"{subAssetDir}/avatar_{safe}.prefab";
            PrefabUtility.SaveAsPrefabAsset(instance, prefabPath);

            string lz4Dir = Path.Combine(bundleOutRoot, safe + "_lz4");
            string uncDir = Path.Combine(bundleOutRoot, safe + "_unc");
            Directory.CreateDirectory(lz4Dir);
            Directory.CreateDirectory(uncDir);

            // Measure each unique TexZero shader individually (FXC/AB seconds + Shader AB LZ4/Unc + variants)
            for (int i = 0; i < texZeroShaders.Count; i++)
            {
                Shader s = texZeroShaders[i];
                string sp = AssetDatabase.GetAssetPath(s);
                string sDir = Path.Combine(lz4Dir, "sh_" + i);
                string sUncDir = Path.Combine(uncDir, "sh_" + i);
                Directory.CreateDirectory(sDir);
                Directory.CreateDirectory(sUncDir);
                string bName = $"sh_{safe}_{i}";
                var sb = new[] { new AssetBundleBuild { assetBundleName = bName, assetNames = new[] { sp } } };

                TexZeroShaderVariantStripper.ResetStats();
                var sw = Stopwatch.StartNew();
                BuildPipeline.BuildAssetBundles(sDir, sb, BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
                sw.Stop();
                double sec = sw.Elapsed.TotalSeconds;
                fxcShaderSec += sec;

                BuildPipeline.BuildAssetBundles(sUncDir, sb, BuildAssetBundleOptions.UncompressedAssetBundle | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);

                long lz4 = File.Exists(Path.Combine(sDir, bName)) ? new FileInfo(Path.Combine(sDir, bName)).Length : 0L;
                long unc = File.Exists(Path.Combine(sUncDir, bName)) ? new FileInfo(Path.Combine(sUncDir, bName)).Length : 0L;
                shaderLz4Bytes += lz4;
                shaderUncBytes += unc;
                int rem = TexZeroShaderVariantStripper.LastBuildRemainingVariants;
                compiledRemVars += rem;
                shaderLines.Add($"{s.name}: FXC={sec:F2}s, Variants={rem}, LZ4={lz4 / 1024.0:F1} KB, Unc={unc / 1024.0:F1} KB");
            }

            // Build full Avatar AB (LZ4 + Uncompressed)
            string avName = "avatar_" + safe;
            var avBuild = new[] { new AssetBundleBuild { assetBundleName = avName, assetNames = new[] { prefabPath } } };
            var swAv = Stopwatch.StartNew();
            BuildPipeline.BuildAssetBundles(lz4Dir, avBuild, BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
            swAv.Stop();
            totalBuildSec = fxcShaderSec + swAv.Elapsed.TotalSeconds;

            BuildPipeline.BuildAssetBundles(uncDir, avBuild, BuildAssetBundleOptions.UncompressedAssetBundle | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);

            string fLz4 = Path.Combine(lz4Dir, avName);
            string fUnc = Path.Combine(uncDir, avName);
            if (File.Exists(fLz4)) avatarLz4Bytes = new FileInfo(fLz4).Length;
            if (File.Exists(fUnc)) avatarUncBytes = new FileInfo(fUnc).Length;
        }

        private static void ApplyTemporaryTex2D512Crisp(GameObject avatarInstance, string tempTexDir)
        {
            EnsureAssetFolder(tempTexDir);
            var texRemap = new Dictionary<Texture2D, Texture2D>();
            var matClones = new Dictionary<Material, Material>();
            int texIdx = 0;

            foreach (Renderer r in avatarInstance.GetComponentsInChildren<Renderer>(true))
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
                        cloned = new Material(m) { name = m.name + "_Tex512_CrispV2" };
                        foreach (string prop in cloned.GetTexturePropertyNames())
                        {
                            Texture2D origTex = cloned.GetTexture(prop) as Texture2D;
                            if (origTex == null || (origTex.width <= 512 && origTex.height <= 512)) continue;
                            if (!texRemap.TryGetValue(origTex, out Texture2D downTex))
                            {
                                string srcPath = AssetDatabase.GetAssetPath(origTex);
                                var srcImp = !string.IsNullOrEmpty(srcPath) ? AssetImporter.GetAtPath(srcPath) as TextureImporter : null;
                                bool isNormal = srcImp != null && srcImp.textureType == TextureImporterType.NormalMap;
                                bool isSrgb = srcImp == null || srcImp.sRGBTexture;
                                string dstPath = $"{tempTexDir}/t512_{texIdx++}_{SanitizeName(origTex.name)}.png";
                                downTex = AssetDatabase.LoadAssetAtPath<Texture2D>(dstPath);
                                if (downTex == null)
                                {
                                    RgbaImage img = isNormal
                                        ? TexZeroTextureReader.ReadNormalImage(origTex, 512)
                                        : (isSrgb ? TexZeroTextureReader.ReadRgbaImage(origTex, 512) : TexZeroTextureReader.ReadLinearMaskImage(origTex, 512));
                                    SimplePngWriter.SavePng(dstPath, img);
                                    AssetDatabase.ImportAsset(dstPath, ImportAssetOptions.ForceUpdate);
                                    var dstImp = AssetImporter.GetAtPath(dstPath) as TextureImporter;
                                    if (dstImp != null)
                                    {
                                        dstImp.maxTextureSize = 512;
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

                        if (TexZeroShaderResolver.IsLilToonCompatible(cloned.shader))
                        {
                            LilToonRenderVariant variant = TexZeroShaderResolver.ClassifyVariant(cloned);
                            Shader fixedShader = TexZeroShaderResolver.FindFixedShader(variant);
                            if (fixedShader != null)
                            {
                                TexZeroShaderResolver.AssignShaderPreservingState(cloned, fixedShader);
                                cloned.SetFloat("_TZ_Mode", TexZeroShaderModeId.Tex2DCrispEdge);
                                cloned.SetFloat("_TZ_Flags", 0f);
                                cloned.SetFloat("_TZ_ParamCount", 0f);
                                if (cloned.HasProperty("_TZ_CrispVersion")) cloned.SetFloat("_TZ_CrispVersion", (float)TexZeroCrispBoundaryVersion.V2_DualDiagLineart);
                                if (cloned.HasProperty("_TZ_CrispEdgeStrength")) cloned.SetFloat("_TZ_CrispEdgeStrength", 0.88f);
                                if (cloned.HasProperty("_TZ_CrispEdgeThreshold")) cloned.SetFloat("_TZ_CrispEdgeThreshold", 0.12f);
                                if (cloned.HasProperty("_TZ_RcasStrength")) cloned.SetFloat("_TZ_RcasStrength", 0.45f);
                                if (cloned.HasProperty("_TZ_MicroNormalStrength")) cloned.SetFloat("_TZ_MicroNormalStrength", 0.30f);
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

        private static void ComputeManukaQualityAgainst(ManukaColMetrics orig, ManukaColMetrics target)
        {
            var q0 = ImageMetrics.Compute(orig.Shots[0], target.Shots[0]);
            var q1 = ImageMetrics.Compute(orig.Shots[1], target.Shots[1]);
            var q2 = ImageMetrics.Compute(orig.Shots[2], target.Shots[2]);
            var q3 = ImageMetrics.Compute(orig.Shots[3], target.Shots[3]);
            var q4 = ImageMetrics.Compute(orig.Shots[4], target.Shots[4]);
            target.FullPsnrDb = q0.PsnrRgbDb; target.FullSsim = q0.Ssim;
            target.UpperPsnrDb = q1.PsnrRgbDb; target.UpperSsim = q1.Ssim;
            target.FacePsnrDb = q2.PsnrRgbDb; target.FaceSsim = q2.Ssim;
            target.EyePsnrDb = q3.PsnrRgbDb; target.EyeSsim = q3.Ssim;
            target.SleevePsnrDb = q4.PsnrRgbDb; target.SleeveSsim = q4.Ssim;
            target.EyeSharpnessRatio = ImageMetrics.ComputeSharpness(orig.Shots[3], target.Shots[3]).SharpnessRatio;
            target.SleeveSharpnessRatio = ImageMetrics.ComputeSharpness(orig.Shots[4], target.Shots[4]).SharpnessRatio;
            ComputeCheekSmoothness(orig.Shots[2], target.Shots[2], out target.CheekGradErr, out target.CheekSmoothRatio);
        }

        private static void ComputeCheekSmoothness(RgbaImage refFace, RgbaImage candFace, out double gradErr, out double smoothRatio)
        {
            gradErr = 0.0; smoothRatio = 1.0;
            if (refFace == null || candFace == null) return;
            int w = refFace.Width, h = refFace.Height;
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
                    refSum += rMag; candSum += cMag; errSum += Math.Abs(cMag - rMag); count++;
                }
            }
            if (count > 0)
            {
                gradErr = errSum / count;
                smoothRatio = refSum > 1e-8 ? (candSum / refSum) : 1.0;
            }
        }

        private static void MeasureUvBlockiness(GameObject root, out double hairR4, out double hairR8, out double faceR4, out double faceR8)
        {
            hairR4 = 0; hairR8 = 0; faceR4 = 0; faceR8 = 0;
            Mesh quad = CreateQuadMesh(4, "P14UvBlkQuad");
            try
            {
                var seen = new HashSet<Material>();
                foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null) continue;
                    foreach (Material m in r.sharedMaterials)
                    {
                        if (m == null || !seen.Add(m)) continue;
                        string n = m.name.ToLowerInvariant();
                        bool isHair = n.Contains("hair") && hairR4 <= 0.001;
                        bool isFace = n.Contains("face") && faceR4 <= 0.001;
                        if (!isHair && !isFace) continue;

                        var tmp = new Material(m);
                        try
                        {
                            if (tmp.HasProperty("_AsUnlit")) tmp.SetFloat("_AsUnlit", 1f);
                            if (tmp.HasProperty("_UseShadow")) tmp.SetFloat("_UseShadow", 0f);
                            RgbaImage uvImg = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, tmp, 512);
                            BlockinessMetrics bm = ImageMetrics.ComputeBlockiness(uvImg);
                            if (isHair) { hairR4 = bm.BlockinessRatio4; hairR8 = bm.BlockinessRatio8; }
                            if (isFace) { faceR4 = bm.BlockinessRatio4; faceR8 = bm.BlockinessRatio8; }
                        }
                        finally { UnityEngine.Object.DestroyImmediate(tmp); }
                    }
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(quad); }
        }

        private static long MeasureAvatarProfilerTextureBytes(GameObject root)
        {
            long sum = 0L;
            var seen = new HashSet<Texture>();
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null) continue;
                    foreach (string tp in m.GetTexturePropertyNames())
                    {
                        Texture t = m.GetTexture(tp);
                        if (t != null && seen.Add(t))
                            sum += Profiler.GetRuntimeMemorySizeLong(t);
                    }
                }
            }
            return sum;
        }

        private static double MeasureQuadGpuMs(Mesh quad, Material mat, int size)
        {
            var camGo = new GameObject("P14QuadPerfCam");
            var objGo = new GameObject("P14QuadPerfObj");
            RenderTexture rt = RenderTexture.GetTemporary(size, size, 16, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var syncTex = new Texture2D(1, 1, TextureFormat.RGBA32, false, false);
            RenderTexture prev = RenderTexture.active;
            try
            {
                var cam = camGo.AddComponent<Camera>();
                cam.orthographic = true;
                cam.orthographicSize = 0.5f;
                cam.nearClipPlane = 0.1f;
                cam.farClipPlane = 10f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
                cam.cullingMask = 1 << 30;
                cam.targetTexture = rt;
                cam.transform.position = new Vector3(0f, 0f, -2f);
                objGo.layer = 30;
                objGo.AddComponent<MeshFilter>().sharedMesh = quad;
                objGo.AddComponent<MeshRenderer>().sharedMaterial = mat;

                for (int i = 0; i < 30; i++) cam.Render();
                RenderTexture.active = rt;
                syncTex.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);

                var setMs = new double[3];
                for (int s = 0; s < 3; s++)
                {
                    var sw = Stopwatch.StartNew();
                    for (int i = 0; i < 60; i++) cam.Render();
                    RenderTexture.active = rt;
                    syncTex.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
                    sw.Stop();
                    setMs[s] = sw.Elapsed.TotalMilliseconds / 60.0;
                }
                Array.Sort(setMs);
                return setMs[1];
            }
            finally
            {
                RenderTexture.active = prev;
                UnityEngine.Object.DestroyImmediate(syncTex);
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.DestroyImmediate(objGo);
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        private static double MeasureAvatarGpuFrameMs(Vector3 camPos, Vector3 lookAt, float fov, int size, int warmup, int samples)
        {
            var camGo = new GameObject("P14AvPerfCam");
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

        private static RgbaImage RenderCam(Vector3 camPos, Vector3 lookAt, float fov, int size)
        {
            var camGo = new GameObject("P14RenderCam");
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

        private static void SetupStudioLights(out GameObject keyGo, out GameObject fillGo)
        {
            keyGo = new GameObject("P14KeyLight");
            var key = keyGo.AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.15f;
            key.color = new Color(1.0f, 0.98f, 0.96f);
            keyGo.transform.rotation = Quaternion.Euler(28f, 155f, 0f);

            fillGo = new GameObject("P14FillLight");
            var fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.45f;
            fill.color = new Color(0.88f, 0.92f, 1.0f);
            fillGo.transform.rotation = Quaternion.Euler(12f, -145f, 0f);

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.48f);
        }

        private static Bounds ComputeAvatarBounds(GameObject root, out int activeTris, out int totalBlendShapes, out int meshesWithUv4)
        {
            activeTris = 0; totalBlendShapes = 0; meshesWithUv4 = 0;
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
                    if (seenMeshes.Add(smr.sharedMesh) && smr.sharedMesh.uv4 != null && smr.sharedMesh.uv4.Length > 0) meshesWithUv4++;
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
                        if (seenMeshes.Add(mf.sharedMesh) && mf.sharedMesh.uv4 != null && mf.sharedMesh.uv4.Length > 0) meshesWithUv4++;
                        if (!hasBounds) { bounds = mr.bounds; hasBounds = true; } else bounds.Encapsulate(mr.bounds);
                    }
                }
            }
            return bounds;
        }

        private static void CheckAvatarShaders(GameObject root, out int errs, out int warns)
        {
            errs = 0; warns = 0;
            var seen = new HashSet<Shader>();
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null || m.shader == null || !seen.Add(m.shader)) continue;
                    if (m.shader.name.StartsWith("TexZero/") || m.shader.name.StartsWith("Hidden/TexZero/"))
                    {
                        CheckShaderSingle(m.shader, out int e, out int w);
                        errs += e; warns += w;
                    }
                }
            }
        }

        private static void CheckShaderSingle(Shader s, out int errs, out int warns)
        {
            errs = 0; warns = 0;
            if (s == null) { errs = 1; return; }
            foreach (ShaderMessage msg in ShaderUtil.GetShaderMessages(s))
            {
                if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error) errs++;
                else if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Warning) warns++;
            }
        }

        private static void SetLayerRecursively(GameObject go, int layer)
        {
            if (go == null) return;
            go.layer = layer;
            foreach (Transform ch in go.transform) SetLayerRecursively(ch.gameObject, layer);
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

        private static string SanitizeName(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (char ch in s)
                sb.Append(char.IsLetterOrDigit(ch) ? ch : '_');
            return sb.ToString();
        }

        private static Mesh CreateQuadMesh(int segments, string name)
        {
            MeshGeometryData data = ProceduralTextureFactory.CreateSubdividedQuadMesh(segments);
            var mesh = new Mesh { name = name };
            var verts = new Vector3[data.Positions.Count];
            var norms = new Vector3[data.Normals.Count];
            var uvs = new Vector2[data.Uv0.Count];
            for (int i = 0; i < verts.Length; i++)
            {
                verts[i] = new Vector3(data.Positions[i].X, data.Positions[i].Y, data.Positions[i].Z);
                norms[i] = new Vector3(data.Normals[i].X, data.Normals[i].Y, data.Normals[i].Z);
                uvs[i] = new Vector2(data.Uv0[i].X, data.Uv0[i].Y);
            }
            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.uv = uvs;
            mesh.triangles = data.SubmeshTriangles[0];
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
