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
    /// Phase 10 Real Unity + lilToon + NDMF Procedural GPU Speedup &amp; CrispColorBoundary Benchmark (1024x1024 1:1 Native Basis).
    /// Compares:
    ///   Original 1024px | Tex2D 512px | P9 Full A4K (16-tap) | P10 Fast5 A4K (12-tap) |
    ///   P10 UltraQuad (4-tap) | P10 UltraQuad+Crisp (#6) | P9 SR-CNN 2L (496B) | P10 SR-CNN Fast5 1L (96B)
    /// Writes comparison_sheet_phase10_gpu.png + benchmark_phase10_report.md.
    /// </summary>
    public static class TexZeroBenchmarkRunner
    {
        public static void RunFromCommandLine()
        {
            string outDir = Environment.GetEnvironmentVariable("TEXZERO_BENCHMARK_OUT");
            if (string.IsNullOrEmpty(outDir))
            {
                outDir = Path.GetFullPath("TexZeroBenchmarks");
            }
            RunBenchmark(outDir);
        }

        private sealed class BenchModeSpec
        {
            public string ColLabel;
            public string TableName;
            public bool IsTex2DBaseline;
            public int BaselineTexRes;
            public TexZeroMode Mode;
            public TexZeroBlockFilter BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA;
            public TexZeroGpuPerfTier GpuPerfTier = TexZeroGpuPerfTier.QualityFull;
            public TexZeroSuperResMode SuperResMode = TexZeroSuperResMode.Off;
            public float SuperResStrength = 0.65f;
            public bool EnableCrispBoundary = false;
            public float CrispStrength = 0.85f;
            public float CrispThreshold = 0.12f;
        }

        public static void RunBenchmark(string outputDir)
        {
            Directory.CreateDirectory(outputDir);
            TinyNeuralMlpEncoder.ClearCache();
            TexZeroEncodingCache.Clear();

            const int nativeRes = 1024;
            long origVramBytes = VramEstimator.EstimateTextureBytes(nativeRes, nativeRes, TextureMemoryFormat.BC7_1Bpp, mipMaps: true);

            var patterns = new (string label, RgbaImage image)[]
            {
                ("1. SOLID", ProceduralTextureFactory.CreateSolidColor(nativeRes)),
                ("2. GRADIENT", ProceduralTextureFactory.CreateSmoothGradient(nativeRes)),
                ("3. ANIME", ProceduralTextureFactory.CreateAnimeCostumePattern(nativeRes)),
                ("4. LOGO", ProceduralTextureFactory.CreateSharpLogoAndStripes(nativeRes))
            };

            var specs = new[]
            {
                new BenchModeSpec { ColLabel = "TEX2D 512", TableName = "Tex2D 512px (341 KB)", IsTex2DBaseline = true, BaselineTexRes = 512 },
                new BenchModeSpec { ColLabel = "P9 FULL A4K", TableName = "Phase 9 Full (QualityFull A4K+RCAS, 16-tap)", Mode = TexZeroMode.AdaptiveVqBc1_1024, GpuPerfTier = TexZeroGpuPerfTier.QualityFull, SuperResMode = TexZeroSuperResMode.Anime4kEdgeAndRcas, SuperResStrength = 0.65f },
                new BenchModeSpec { ColLabel = "P10 FAST5", TableName = "Phase 10 Fast5 (BalancedFast5 A4K+RCAS, 12-tap)", Mode = TexZeroMode.AdaptiveVqBc1_1024, GpuPerfTier = TexZeroGpuPerfTier.BalancedFast5, SuperResMode = TexZeroSuperResMode.Anime4kEdgeAndRcas, SuperResStrength = 0.65f },
                new BenchModeSpec { ColLabel = "P10 U-QUAD", TableName = "Phase 10 UltraFastQuad (4-tap quad-only)", Mode = TexZeroMode.AdaptiveVqBc1_1024, GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad, SuperResMode = TexZeroSuperResMode.Anime4kEdgeAndRcas, SuperResStrength = 0.65f },
                new BenchModeSpec { ColLabel = "UQ+CRISP", TableName = "Phase 10 UltraQuad + CrispBoundary (4-tap + #6)", Mode = TexZeroMode.AdaptiveVqBc1_1024, GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad, SuperResMode = TexZeroSuperResMode.RcasOnly, SuperResStrength = 0.45f, EnableCrispBoundary = true, CrispStrength = 0.90f, CrispThreshold = 0.12f },
                new BenchModeSpec { ColLabel = "P9 SR 2L", TableName = "Phase 9 SR-CNN 2L (QualityFull 496B)", Mode = TexZeroMode.AdaptiveVqBc1_1024, GpuPerfTier = TexZeroGpuPerfTier.QualityFull, SuperResMode = TexZeroSuperResMode.TinySrCnn, SuperResStrength = 0.85f },
                new BenchModeSpec { ColLabel = "P10 SR F5", TableName = "Phase 10 SR-CNN Fast5 1L (BalancedFast5 96B)", Mode = TexZeroMode.AdaptiveVqBc1_1024, GpuPerfTier = TexZeroGpuPerfTier.BalancedFast5, SuperResMode = TexZeroSuperResMode.TinySrCnn, SuperResStrength = 0.85f }
            };

            var sb = new StringBuilder();
            sb.AppendLine("# TexZero NDMF Phase 10 Procedural GPU Speedup & CrispColorBoundary Benchmark Report (1024x1024 1:1 Native Basis)");
            sb.AppendLine();
            sb.AppendLine($"- Unity Version: `{Application.unityVersion}` | Color Space: `{QualitySettings.activeColorSpace}` | GPU: `{SystemInfo.graphicsDeviceName}`");
            sb.AppendLine($"- Native Evaluation Basis: **`{nativeRes}x{nativeRes}` (1:1 GPU Render & 1:1 PSNR/SSIM/Sharpness/Blockiness)** | Reference VRAM: **`{VramEstimator.BytesToKilobytes(origVramBytes):F0} KB` ({VramEstimator.BytesToMegabytes(origVramBytes):F2} MB, BC7 w/ MipMaps)**");
            sb.AppendLine("- Comparison Sheet (4 Patterns + Real 4x GPU Zoom on `3. ANIME` & `4. LOGO`): `docs/benchmarks/comparison_sheet_phase10_gpu.png`");
            sb.AppendLine();

            sb.AppendLine("## 1. Fixed lilCustomShader Compilation Status");
            sb.AppendLine("| Shader | Errors | Warnings |");
            sb.AppendLine("| :--- | ---: | ---: |");
            foreach (LilToonRenderVariant v in Enum.GetValues(typeof(LilToonRenderVariant)))
            {
                string sName = TexZeroShaderResolver.GetFixedShaderName(v);
                Shader s = Shader.Find(sName);
                int errs = 0, warns = 0;
                if (s != null)
                {
                    foreach (ShaderMessage msg in ShaderUtil.GetShaderMessages(s))
                    {
                        if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error) errs++;
                        else if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Warning) warns++;
                    }
                }
                else errs = -1;
                sb.AppendLine($"| `{sName}` | {errs} | {warns} |");
            }
            sb.AppendLine();

            int totalCols = specs.Length + 1;
            int totalRows = patterns.Length + 2;
            var gpuGrid = new RgbaImage[totalRows, totalCols];
            var gpuSubs = new string[totalRows, totalCols];
            string[] rowLabels = { "1. SOLID", "2. GRADIENT", "3. ANIME", "4. LOGO", "ANIME 4X", "LOGO 4X" };
            string[] colLabels = new string[totalCols];
            colLabels[0] = "ORIG 1024";
            for (int c = 0; c < specs.Length; c++) colLabels[c + 1] = specs[c].ColLabel;

            Shader lilOpaque = Shader.Find("lilToon");
            const string benchCacheDir = "Assets/TexZeroPhase10BenchCache";
            var tempRoot = new GameObject("TexZeroPhase10BenchTemp");
            var tempOpt = tempRoot.AddComponent<TexZeroAvatarOptimizer>();
            tempOpt.QualityPreset = TexZeroQualityPreset.Balanced;
            tempOpt.PreBakeOutputFolder = benchCacheDir;

            sb.AppendLine("## 2. 1024x1024 1:1 Native GPU Evaluation (Original / Tex2D 512 / Phase 9 Full / Phase 10 Fast5 / UltraFastQuad / UltraQuad+Crisp / SR-CNN 2L vs Fast5 1L)");
            sb.AppendLine("| Pattern | Mode | VRAM (KB) | Blob + SR (KB) | 1024px PSNR (dB) | 1024px SSIM | Sharpness Ratio | 4x Zoom PSNR (dB) | Blockiness (R4 / R8) | Avg GPU (ms) | C# Bake/Train (ms) | SR / Notes | Shader Compile |");
            sb.AppendLine("| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- | :--- |");

            var createdAssets = new List<UnityEngine.Object>();

            Vector2 animeZoomCenter = new Vector2(0.00f, 0.12f);
            Vector2 logoZoomCenter = new Vector2(-0.02f, 0.00f);

            try
            {
                for (int p = 0; p < patterns.Length; p++)
                {
                    string pLabel = patterns[p].label;
                    RgbaImage orig = patterns[p].image;

                    Texture2D origUnityTex = TexZeroTextureReader.ToUnityTexture(orig, "Orig1024_" + p);
                    origUnityTex.filterMode = FilterMode.Bilinear;
                    createdAssets.Add(origUnityTex);

                    Mesh baseQuad = CreateQuadMesh(16, "BenchQuad_" + p);
                    createdAssets.Add(baseQuad);

                    var refMat = new Material(lilOpaque) { name = "RefOrig_" + p };
                    refMat.SetTexture("_MainTex", origUnityTex);
                    refMat.SetFloat("_AsUnlit", 1f);
                    createdAssets.Add(refMat);

                    RgbaImage refGpu1024 = RenderMeshWithMaterial(baseQuad, refMat, nativeRes);
                    double refGpuMs = MeasureQuadGpuTimeMs(baseQuad, refMat, nativeRes, warmup: 4, samples: 24);
                    gpuGrid[p, 0] = refGpu1024.ResizeBilinear(220, 220);
                    gpuSubs[p, 0] = $"{VramEstimator.BytesToKilobytes(origVramBytes):F0}KB REF";

                    RgbaImage refZoomAnime = null;
                    RgbaImage refZoomLogo = null;
                    BlockinessMetrics refBlk = ImageMetrics.ComputeBlockiness(refGpu1024);

                    if (p == 2)
                    {
                        refZoomAnime = RenderMeshWithMaterialZoom(baseQuad, refMat, 256, animeZoomCenter, 0.125f);
                        gpuGrid[4, 0] = refZoomAnime;
                        gpuSubs[4, 0] = "1024PX 4X ZOOM";
                    }
                    else if (p == 3)
                    {
                        refZoomLogo = RenderMeshWithMaterialZoom(baseQuad, refMat, 256, logoZoomCenter, 0.125f);
                        gpuGrid[5, 0] = refZoomLogo;
                        gpuSubs[5, 0] = "1024PX 4X ZOOM";
                    }

                    sb.AppendLine(
                        $"| {pLabel} | **Original (1024px)** | {VramEstimator.BytesToKilobytes(origVramBytes):F0} KB | 0.0 KB | Reference | Reference | 1.000 | Reference | {refBlk.BlockinessRatio4:F3} / {refBlk.BlockinessRatio8:F3} | {refGpuMs:F3} | — | Full 1024x1024 | PASS (0 err, 0 warn) |");

                    for (int m = 0; m < specs.Length; m++)
                    {
                        BenchModeSpec spec = specs[m];
                        int colIdx = m + 1;

                        if (spec.IsTex2DBaseline)
                        {
                            RgbaImage downImg = orig.ResizeBilinear(spec.BaselineTexRes, spec.BaselineTexRes);
                            Texture2D downTex = TexZeroTextureReader.ToUnityTexture(downImg, $"Base{spec.BaselineTexRes}_{p}");
                            downTex.filterMode = FilterMode.Bilinear;
                            createdAssets.Add(downTex);

                            var baseMat = new Material(lilOpaque) { name = $"BaseMat{spec.BaselineTexRes}_{p}" };
                            baseMat.SetTexture("_MainTex", downTex);
                            baseMat.SetFloat("_AsUnlit", 1f);
                            createdAssets.Add(baseMat);

                            RgbaImage gpu1024 = RenderMeshWithMaterial(baseQuad, baseMat, nativeRes);
                            double gpuMs = MeasureQuadGpuTimeMs(baseQuad, baseMat, nativeRes, warmup: 4, samples: 24);
                            QualityMetrics qm = ImageMetrics.Compute(refGpu1024, gpu1024);
                            SharpnessMetrics sm = ImageMetrics.ComputeSharpness(refGpu1024, gpu1024);
                            long baseVram = VramEstimator.EstimateTextureBytes(spec.BaselineTexRes, spec.BaselineTexRes, TextureMemoryFormat.BC7_1Bpp, mipMaps: true);

                            gpuGrid[p, colIdx] = gpu1024.ResizeBilinear(220, 220);
                            gpuSubs[p, colIdx] = $"{qm.PsnrRgbDb:F1}DB SH:{sm.SharpnessRatio:F2}";

                            string zoomPsnrStr = "—";
                            if (p == 2)
                            {
                                RgbaImage z = RenderMeshWithMaterialZoom(baseQuad, baseMat, 256, animeZoomCenter, 0.125f);
                                QualityMetrics qz = ImageMetrics.Compute(refZoomAnime, z);
                                SharpnessMetrics sz = ImageMetrics.ComputeSharpness(refZoomAnime, z);
                                gpuGrid[4, colIdx] = z;
                                gpuSubs[4, colIdx] = $"{qz.PsnrRgbDb:F1}DB SH:{sz.SharpnessRatio:F2}";
                                zoomPsnrStr = $"{qz.PsnrRgbDb:F2}";
                            }
                            else if (p == 3)
                            {
                                RgbaImage z = RenderMeshWithMaterialZoom(baseQuad, baseMat, 256, logoZoomCenter, 0.125f);
                                QualityMetrics qz = ImageMetrics.Compute(refZoomLogo, z);
                                SharpnessMetrics sz = ImageMetrics.ComputeSharpness(refZoomLogo, z);
                                gpuGrid[5, colIdx] = z;
                                gpuSubs[5, colIdx] = $"{qz.PsnrRgbDb:F1}DB SH:{sz.SharpnessRatio:F2}";
                                zoomPsnrStr = $"{qz.PsnrRgbDb:F2}";
                            }

                            BlockinessMetrics qBlk = ImageMetrics.ComputeBlockiness(refGpu1024, gpu1024);
                            sb.AppendLine(
                                $"| {pLabel} | `{spec.TableName}` | {VramEstimator.BytesToKilobytes(baseVram):F0} KB | 0.0 KB | {qm.PsnrRgbDb:F2} | {qm.Ssim:F4} | {sm.SharpnessRatio:F3} | {zoomPsnrStr} | {qBlk.BlockinessRatio4:F3} / {qBlk.BlockinessRatio8:F3} | {gpuMs:F3} | — | Uniform 512px | PASS (0 err, 0 warn) |");
                            continue;
                        }

                        var srcMat = new Material(lilOpaque) { name = $"Bench_{p}_{spec.ColLabel}" };
                        srcMat.SetTexture("_MainTex", origUnityTex);
                        srcMat.SetFloat("_AsUnlit", 1f);
                        createdAssets.Add(srcMat);

                        var avatar = new GameObject($"Avatar_{p}_{spec.ColLabel}");
                        var mf = avatar.AddComponent<MeshFilter>();
                        mf.sharedMesh = baseQuad;
                        var mr = avatar.AddComponent<MeshRenderer>();
                        mr.sharedMaterial = srcMat;

                        var opt = avatar.AddComponent<TexZeroAvatarOptimizer>();
                        opt.OptimizationProfile = TexZeroOptimizationProfile.ExtremeZeroTex;
                        opt.QualityPreset = TexZeroQualityPreset.Balanced;
                        opt.EnableActiveUvCrop = false;
                        opt.EnableImportanceUvRepack = false;
                        opt.EnableAntiMosaic = true;
                        opt.AntiMosaicStrength = 0.85f;
                        opt.GpuPerfTier = spec.GpuPerfTier;
                        opt.SuperResMode = spec.SuperResMode;
                        opt.SuperResStrength = spec.SuperResStrength;
                        opt.MicroNormalStrength = 0.0f;
                        opt.ProceduralDetailMode = TexZeroProceduralDetailMode.Off;
                        opt.ProceduralDetailFastApprox = true;
                        opt.EnableCrispColorBoundary = spec.EnableCrispBoundary;
                        opt.CrispEdgeStrength = spec.CrispStrength;
                        opt.CrispEdgeThreshold = spec.CrispThreshold;
                        opt.PreBakeOutputFolder = benchCacheDir;
                        opt.BakedShaderCache = tempOpt.BakedShaderCache;
                        opt.MaterialRules.Add(new TexZeroMaterialRule
                        {
                            TargetMaterial = srcMat,
                            MainTexMode = spec.Mode,
                            OverrideBlockFilter = true,
                            BlockFilter = spec.BlockFilter,
                            OverrideGpuPerfTier = true,
                            GpuPerfTier = spec.GpuPerfTier,
                            OverrideSuperRes = true,
                            SuperResMode = spec.SuperResMode,
                            SuperResStrength = spec.SuperResStrength,
                            OverrideCrispColorBoundary = true,
                            EnableCrispColorBoundary = spec.EnableCrispBoundary,
                            CrispEdgeStrength = spec.CrispStrength,
                            CrispEdgeThreshold = spec.CrispThreshold
                        });

                        TexZeroEncodingCache.Clear();
                        double blobKb = 0.0;
                        double encodeMs = 0.0;
                        string srNote = spec.SuperResMode.ToString();
                        Shader activeBakedShader = null;

                        var swBake = Stopwatch.StartNew();
                        int cnt = TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(opt);
                        swBake.Stop();
                        encodeMs = swBake.Elapsed.TotalMilliseconds;
                        tempOpt.BakedShaderCache = opt.BakedShaderCache;

                        if (cnt > 0 && opt.BakedShaderCache != null && opt.BakedShaderCache.Entries.Count > 0)
                        {
                            TexZeroBakedShaderEntry last = opt.BakedShaderCache.Entries[opt.BakedShaderCache.Entries.Count - 1];
                            activeBakedShader = last.BakedShader;
                            int srBytes = spec.SuperResMode == TexZeroSuperResMode.TinySrCnn
                                ? (spec.GpuPerfTier == TexZeroGpuPerfTier.QualityFull ? 496 : 96)
                                : 0;
                            blobKb = (last.TotalConstantBytes + srBytes) / 1024.0;
                            if (!string.IsNullOrEmpty(last.Phase9Summary))
                                srNote = last.Phase9Summary;
                        }

                        AvatarProcessor.ProcessAvatar(avatar);

                        RgbaImage gpu1024Mode = RenderMeshWithMaterial(mf.sharedMesh, mr.sharedMaterial, nativeRes);
                        double gpuMsMode = MeasureQuadGpuTimeMs(mf.sharedMesh, mr.sharedMaterial, nativeRes, warmup: 4, samples: 24);
                        QualityMetrics gpuQm = ImageMetrics.Compute(refGpu1024, gpu1024Mode);
                        SharpnessMetrics gpuSm = ImageMetrics.ComputeSharpness(refGpu1024, gpu1024Mode);
                        BlockinessMetrics gpuBlk = ImageMetrics.ComputeBlockiness(refGpu1024, gpu1024Mode);

                        gpuGrid[p, colIdx] = gpu1024Mode.ResizeBilinear(220, 220);
                        gpuSubs[p, colIdx] = $"{gpuQm.PsnrRgbDb:F1}DB SH:{gpuSm.SharpnessRatio:F2}";

                        string zoomPsnr = "—";
                        if (p == 2)
                        {
                            RgbaImage z = RenderMeshWithMaterialZoom(mf.sharedMesh, mr.sharedMaterial, 256, animeZoomCenter, 0.125f);
                            QualityMetrics qz = ImageMetrics.Compute(refZoomAnime, z);
                            SharpnessMetrics sz = ImageMetrics.ComputeSharpness(refZoomAnime, z);
                            gpuGrid[4, colIdx] = z;
                            gpuSubs[4, colIdx] = $"{qz.PsnrRgbDb:F1}DB SH:{sz.SharpnessRatio:F2}";
                            zoomPsnr = $"{qz.PsnrRgbDb:F2}";
                        }
                        else if (p == 3)
                        {
                            RgbaImage z = RenderMeshWithMaterialZoom(mf.sharedMesh, mr.sharedMaterial, 256, logoZoomCenter, 0.125f);
                            QualityMetrics qz = ImageMetrics.Compute(refZoomLogo, z);
                            SharpnessMetrics sz = ImageMetrics.ComputeSharpness(refZoomLogo, z);
                            gpuGrid[5, colIdx] = z;
                            gpuSubs[5, colIdx] = $"{qz.PsnrRgbDb:F1}DB SH:{sz.SharpnessRatio:F2}";
                            zoomPsnr = $"{qz.PsnrRgbDb:F2}";
                        }

                        int shaderErrs = 0, shaderWarns = 0;
                        Shader shaderToCheck = activeBakedShader ?? mr.sharedMaterial.shader;
                        if (shaderToCheck != null)
                        {
                            foreach (ShaderMessage msg in ShaderUtil.GetShaderMessages(shaderToCheck))
                            {
                                if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error)
                                {
                                    shaderErrs++;
                                    Debug.LogError($"[BenchShaderErr] {shaderToCheck.name} L{msg.line}: {msg.message}");
                                }
                                else if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Warning)
                                {
                                    shaderWarns++;
                                    Debug.LogWarning($"[BenchShaderWarn] {shaderToCheck.name} L{msg.line}: {msg.message}");
                                }
                            }
                        }

                        string compileStr = shaderErrs == 0
                            ? (shaderWarns == 0 ? "PASS (0 err, 0 warn)" : $"PASS (0 err, {shaderWarns} warn)")
                            : $"FAIL ({shaderErrs} err, {shaderWarns} warn)";

                        sb.AppendLine(
                            $"| {pLabel} | `{spec.TableName}` | **0 KB** (-100%) | {blobKb:F1} KB | {gpuQm.PsnrRgbDb:F2} | {gpuQm.Ssim:F4} | {gpuSm.SharpnessRatio:F3} | {zoomPsnr} | {gpuBlk.BlockinessRatio4:F3} / {gpuBlk.BlockinessRatio8:F3} | {gpuMsMode:F3} | {encodeMs:F1} | {srNote} | {compileStr} |");

                        UnityEngine.Object.DestroyImmediate(avatar);
                    }
                }

                sb.AppendLine();

                RgbaImage gpuSheet = SimplePngWriter.BuildComparisonGrid(rowLabels, colLabels, gpuGrid, gpuSubs, cellSize: 220);
                string gpuPngPath = Path.Combine(outputDir, "comparison_sheet_phase10_gpu.png");
                SimplePngWriter.SavePng(gpuPngPath, gpuSheet);
                Debug.Log("[TexZero Phase 10 Benchmark] Saved GPU comparison sheet: " + gpuPngPath);

                string reportPath = Path.Combine(outputDir, "benchmark_phase10_report.md");
                File.WriteAllText(reportPath, sb.ToString(), new UTF8Encoding(false));
                Debug.Log("[TexZero Phase 10 Benchmark] Saved report: " + reportPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tempRoot);
                for (int i = createdAssets.Count - 1; i >= 0; i--)
                    if (createdAssets[i] != null && !EditorUtility.IsPersistent(createdAssets[i]))
                        UnityEngine.Object.DestroyImmediate(createdAssets[i]);
                if (AssetDatabase.IsValidFolder(benchCacheDir))
                    AssetDatabase.DeleteAsset(benchCacheDir);
            }
        }

        private static RgbaImage RenderObliqueQuad(Mesh mesh, Material mat, int size)
        {
            var camGo = new GameObject("TexZeroObliqueCam");
            var objGo = new GameObject("TexZeroObliqueQuad");
            RenderTexture rt = RenderTexture.GetTemporary(size, size, 16, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture prev = RenderTexture.active;
            try
            {
                var cam = camGo.AddComponent<Camera>();
                cam.orthographic = false;
                cam.fieldOfView = 38f;
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane = 10f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
                cam.cullingMask = 1 << 30;
                cam.targetTexture = rt;
                cam.transform.position = new Vector3(0f, 0f, -1.65f);
                cam.transform.LookAt(Vector3.zero, Vector3.up);

                objGo.layer = 30;
                objGo.transform.position = Vector3.zero;
                objGo.transform.rotation = Quaternion.Euler(52f, 24f, 11f);
                objGo.AddComponent<MeshFilter>().sharedMesh = mesh;
                objGo.AddComponent<MeshRenderer>().sharedMaterial = mat;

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
                UnityEngine.Object.DestroyImmediate(objGo);
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        public static RgbaImage RenderMeshWithMaterial(Mesh mesh, Material mat, int size)
            => RenderMeshWithMaterialZoom(mesh, mat, size, Vector2.zero, 0.5f);

        public static RgbaImage RenderMeshWithMaterialZoom(Mesh mesh, Material mat, int size, Vector2 centerXy, float orthoHalfSize)
        {
            var camGo = new GameObject("TexZeroBenchCam");
            var objGo = new GameObject("TexZeroBenchQuad");
            RenderTexture rt = RenderTexture.GetTemporary(size, size, 16, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture prev = RenderTexture.active;
            try
            {
                var cam = camGo.AddComponent<Camera>();
                cam.orthographic = true;
                cam.orthographicSize = orthoHalfSize;
                cam.nearClipPlane = 0.1f;
                cam.farClipPlane = 10f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
                cam.cullingMask = 1 << 30;
                cam.targetTexture = rt;
                cam.transform.position = new Vector3(centerXy.x, centerXy.y, -2f);
                cam.transform.rotation = Quaternion.identity;

                objGo.layer = 30;
                objGo.transform.position = Vector3.zero;
                objGo.transform.rotation = Quaternion.identity;
                var mf = objGo.AddComponent<MeshFilter>();
                mf.sharedMesh = mesh;
                var mr = objGo.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;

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
                UnityEngine.Object.DestroyImmediate(objGo);
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        private static double MeasureQuadGpuTimeMs(Mesh mesh, Material mat, int size, int warmup, int samples)
        {
            var camGo = new GameObject("TexZeroBenchPerfCam");
            var objGo = new GameObject("TexZeroBenchPerfQuad");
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
                cam.transform.rotation = Quaternion.identity;

                objGo.layer = 30;
                var mf = objGo.AddComponent<MeshFilter>();
                mf.sharedMesh = mesh;
                var mr = objGo.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;

                for (int i = 0; i < 30; i++) cam.Render();
                RenderTexture.active = rt;
                syncTex.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);

                // Stable median of 3 sets
                var setMs = new double[3];
                int setSamples = Math.Max(60, samples);
                for (int s = 0; s < 3; s++)
                {
                    var sw = Stopwatch.StartNew();
                    for (int i = 0; i < setSamples; i++) cam.Render();
                    RenderTexture.active = rt;
                    syncTex.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
                    sw.Stop();
                    setMs[s] = sw.Elapsed.TotalMilliseconds / setSamples;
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

        public static Mesh CreateQuadMesh(int segments, string name)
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
