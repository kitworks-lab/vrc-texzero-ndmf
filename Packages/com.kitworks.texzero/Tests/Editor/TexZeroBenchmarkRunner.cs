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
    /// Phase 12 Real Unity + lilToon + NDMF Procedural GPU Benchmark (1024x1024 1:1 Native Basis).
    /// Patterns: Gradient / Anime / Logo / Plaid / HairStrands (+ real 4x GPU Zoom).
    /// Compares:
    ///   Original 1024px | Tex2D 512 Crisp v2 Base vs +RCAS/MN | Tex2D 256 Crisp v2 Base vs +RCAS/MN |
    ///   Phase 11 YCoCgRes (Legacy) vs Phase 12 YCoCgRes FastFXC+Adaptive |
    ///   Phase 12 AVQ FastFXC | Phase 12 AdaptiveDct FastFXC | Phase 12 EdgeSplitSmoothBaked FastFXC
    /// Writes comparison_sheet_phase12_gpu.png + benchmark_phase12_report.md.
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
            public bool IsTex2DCrisp;
            public int BaselineTexRes;
            public float Tex2DRcasStrength = 0.0f;
            public float Tex2DMicroNormalStrength = 0.0f;
            public TexZeroMode Mode;
            public TexZeroBlockFilter BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA;
            public TexZeroGpuPerfTier GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad;
            public TexZeroSuperResMode SuperResMode = TexZeroSuperResMode.Off;
            public float SuperResStrength = 0.45f;
            public bool EnableCrispBoundary = false;
            public TexZeroCrispBoundaryVersion CrispVersion = TexZeroCrispBoundaryVersion.V1_AxisDiag;
            public float CrispStrength = 0.88f;
            public float CrispThreshold = 0.12f;
            public bool LegacyPhase11YCoCg = false;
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
                ("1. GRADIENT", ProceduralTextureFactory.CreateSmoothGradient(nativeRes)),
                ("2. ANIME", ProceduralTextureFactory.CreateAnimeCostumePattern(nativeRes)),
                ("3. LOGO", ProceduralTextureFactory.CreateSharpLogoAndStripes(nativeRes)),
                ("4. PLAID", ProceduralTextureFactory.CreatePlaidPattern(nativeRes)),
                ("5. HAIR", ProceduralTextureFactory.CreateHairStrandsPattern(nativeRes))
            };

            var specs = new[]
            {
                new BenchModeSpec { ColLabel = "T2D 512 V2", TableName = "Tex2D 512px + Crisp v2 Base (341 KB, 0-bake)", IsTex2DBaseline = true, IsTex2DCrisp = true, BaselineTexRes = 512, CrispVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart, CrispStrength = 0.88f, Tex2DRcasStrength = 0.0f, Tex2DMicroNormalStrength = 0.0f },
                new BenchModeSpec { ColLabel = "T2D 512+ENH", TableName = "Tex2D 512px + Crisp v2 + RCAS/MN (341 KB, 0-bake)", IsTex2DBaseline = true, IsTex2DCrisp = true, BaselineTexRes = 512, CrispVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart, CrispStrength = 0.88f, Tex2DRcasStrength = 0.45f, Tex2DMicroNormalStrength = 0.30f },
                new BenchModeSpec { ColLabel = "T2D 256 V2", TableName = "Tex2D 256px + Crisp v2 Base (85 KB, 0-bake)", IsTex2DBaseline = true, IsTex2DCrisp = true, BaselineTexRes = 256, CrispVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart, CrispStrength = 0.90f, Tex2DRcasStrength = 0.0f, Tex2DMicroNormalStrength = 0.0f },
                new BenchModeSpec { ColLabel = "T2D 256+ENH", TableName = "Tex2D 256px + Crisp v2 + RCAS/MN (85 KB, 0-bake)", IsTex2DBaseline = true, IsTex2DCrisp = true, BaselineTexRes = 256, CrispVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart, CrispStrength = 0.90f, Tex2DRcasStrength = 0.45f, Tex2DMicroNormalStrength = 0.30f },
                new BenchModeSpec { ColLabel = "P11 YCOCG", TableName = "Phase 11 YCoCgRes1024 Legacy + UQ + Crisp v2 (0 KB)", Mode = TexZeroMode.YCoCgResidual1024, GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad, SuperResMode = TexZeroSuperResMode.RcasOnly, SuperResStrength = 0.45f, EnableCrispBoundary = true, CrispVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart, CrispStrength = 0.88f, LegacyPhase11YCoCg = true },
                new BenchModeSpec { ColLabel = "P12 YCOCG+A", TableName = "Phase 12 YCoCgRes1024 FastFXC + Adaptive + UQ + Crisp v2 (0 KB)", Mode = TexZeroMode.YCoCgResidual1024, GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad, SuperResMode = TexZeroSuperResMode.RcasOnly, SuperResStrength = 0.45f, EnableCrispBoundary = true, CrispVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart, CrispStrength = 0.88f, LegacyPhase11YCoCg = false },
                new BenchModeSpec { ColLabel = "P12 AVQ", TableName = "Phase 12 ZeroTex AVQ FastFXC + UQ + Crisp v2 (0 KB)", Mode = TexZeroMode.AdaptiveVqBc1_1024, GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad, SuperResMode = TexZeroSuperResMode.RcasOnly, SuperResStrength = 0.45f, EnableCrispBoundary = true, CrispVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart, CrispStrength = 0.88f },
                new BenchModeSpec { ColLabel = "P12 ADCT", TableName = "Phase 12 ZeroTex AdaptiveDct1024 FastFXC + UQ + Crisp v2 (0 KB)", Mode = TexZeroMode.AdaptiveDct_1024, GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad, SuperResMode = TexZeroSuperResMode.RcasOnly, SuperResStrength = 0.40f, EnableCrispBoundary = true, CrispVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart, CrispStrength = 0.88f },
                new BenchModeSpec { ColLabel = "P12 EDGESPL", TableName = "Phase 12 ZeroTex EdgeSplitSmooth FastFXC + Crisp v2 (0 KB)", Mode = TexZeroMode.EdgeSplitSmoothBaked, GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad, SuperResMode = TexZeroSuperResMode.RcasOnly, SuperResStrength = 0.35f, EnableCrispBoundary = true, CrispVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart, CrispStrength = 0.90f }
            };

            var sb = new StringBuilder();
            sb.AppendLine("# TexZero NDMF Phase 12 Procedural GPU Benchmark Report (1024x1024 1:1 Native Basis)");
            sb.AppendLine();
            sb.AppendLine($"- Unity Version: `{Application.unityVersion}` | Color Space: `{QualitySettings.activeColorSpace}` | GPU: `{SystemInfo.graphicsDeviceName}`");
            sb.AppendLine($"- Native Evaluation Basis: **`{nativeRes}x{nativeRes}` (1:1 GPU Render & 1:1 PSNR/SSIM/Sharpness/Blockiness)** | Reference VRAM: **`{VramEstimator.BytesToKilobytes(origVramBytes):F0} KB` ({VramEstimator.BytesToMegabytes(origVramBytes):F2} MB, BC7 w/ MipMaps)**");
            sb.AppendLine("- Patterns: `1. GRADIENT`, `2. ANIME`, `3. LOGO`, `4. PLAID`, `5. HAIR` (+ 4x GPU Zoom on `ANIME`, `LOGO`, `PLAID`, `HAIR`)");
            sb.AppendLine("- Comparison Sheet: `docs/benchmarks/comparison_sheet_phase12_gpu.png`");
            sb.AppendLine();

            sb.AppendLine("## 1. Fixed lilCustomShader Compilation Status (Including Phase 12 Tex2DCrispEdge + RCAS/MN/PD)");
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
            int totalRows = patterns.Length + 4; // 5 patterns + 4x zoom for Anime, Logo, Plaid, Hair
            var gpuGrid = new RgbaImage[totalRows, totalCols];
            var gpuSubs = new string[totalRows, totalCols];
            string[] rowLabels = { "1. GRADIENT", "2. ANIME", "3. LOGO", "4. PLAID", "5. HAIR", "ANIME 4X", "LOGO 4X", "PLAID 4X", "HAIR 4X" };
            string[] colLabels = new string[totalCols];
            colLabels[0] = "ORIG 1024";
            for (int c = 0; c < specs.Length; c++) colLabels[c + 1] = specs[c].ColLabel;

            Shader lilOpaque = Shader.Find("lilToon");
            Shader tzOpaque = TexZeroShaderResolver.FindFixedShader(LilToonRenderVariant.Opaque);
            const string benchCacheDir = "Assets/TexZeroPhase12BenchCache";
            var tempRoot = new GameObject("TexZeroPhase12BenchTemp");
            var tempOpt = tempRoot.AddComponent<TexZeroAvatarOptimizer>();
            tempOpt.QualityPreset = TexZeroQualityPreset.Balanced;
            tempOpt.PreBakeOutputFolder = benchCacheDir;

            sb.AppendLine("## 2. 1024x1024 1:1 Native GPU Evaluation (Phase 12 YCoCgRes Adaptive/FastFXC, Tex2D Crisp v2 + RCAS/MN & ZeroTex Fast Paths)");
            sb.AppendLine("| Pattern | Mode | VRAM (KB) | Blob (KB) | 1024px PSNR (dB) | 1024px SSIM | Sharpness Ratio | 4x Zoom PSNR (dB) | 4x Zoom Sharpness | Blockiness (R4 / R8) | Avg GPU (ms) | C# Bake (ms) | Notes | Compile |");
            sb.AppendLine("| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- | :--- |");

            var createdAssets = new List<UnityEngine.Object>();

            Vector2 animeZoomCenter = new Vector2(0.00f, 0.12f);
            Vector2 logoZoomCenter = new Vector2(-0.02f, 0.00f);
            Vector2 plaidZoomCenter = new Vector2(0.06f, 0.06f);
            Vector2 hairZoomCenter = new Vector2(-0.18f, -0.14f); // covers oblique hair strands + eyelash + cheek blush!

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
                    gpuGrid[p, 0] = refGpu1024.ResizeBilinear(192, 192);
                    gpuSubs[p, 0] = $"{VramEstimator.BytesToKilobytes(origVramBytes):F0}KB REF";

                    RgbaImage refZoom = null;
                    int zoomRow = -1;
                    Vector2 zoomCenter = Vector2.zero;
                    if (p == 1) { zoomRow = 5; zoomCenter = animeZoomCenter; }
                    else if (p == 2) { zoomRow = 6; zoomCenter = logoZoomCenter; }
                    else if (p == 3) { zoomRow = 7; zoomCenter = plaidZoomCenter; }
                    else if (p == 4) { zoomRow = 8; zoomCenter = hairZoomCenter; }

                    if (zoomRow >= 0)
                    {
                        refZoom = RenderMeshWithMaterialZoom(baseQuad, refMat, 256, zoomCenter, 0.125f);
                        gpuGrid[zoomRow, 0] = refZoom;
                        gpuSubs[zoomRow, 0] = "1024PX 4X ZOOM";
                    }

                    BlockinessMetrics refBlk = ImageMetrics.ComputeBlockiness(refGpu1024);
                    sb.AppendLine(
                        $"| {pLabel} | **Original (1024px)** | {VramEstimator.BytesToKilobytes(origVramBytes):F0} KB | 0.0 KB | Reference | Reference | 1.000 | Reference | 1.000 | {refBlk.BlockinessRatio4:F3} / {refBlk.BlockinessRatio8:F3} | {refGpuMs:F3} | — | Full 1024x1024 | PASS (0/0) |");

                    for (int m = 0; m < specs.Length; m++)
                    {
                        BenchModeSpec spec = specs[m];
                        int colIdx = m + 1;

                        if (spec.IsTex2DBaseline)
                        {
                            RgbaImage downImg = orig.ResizeBilinear(spec.BaselineTexRes, spec.BaselineTexRes);
                            Texture2D downTex = TexZeroTextureReader.ToUnityTexture(downImg, $"Base{spec.BaselineTexRes}_{p}_{m}");
                            downTex.filterMode = FilterMode.Bilinear;
                            createdAssets.Add(downTex);

                            Material baseMat;
                            if (spec.IsTex2DCrisp)
                            {
                                baseMat = new Material(tzOpaque) { name = $"CrispMat{spec.BaselineTexRes}_{p}_{m}" };
                                baseMat.SetTexture("_MainTex", downTex);
                                baseMat.SetFloat("_AsUnlit", 1f);
                                baseMat.SetFloat("_TZ_Mode", TexZeroShaderModeId.Tex2DCrispEdge);
                                baseMat.SetFloat("_TZ_CrispVersion", (float)spec.CrispVersion);
                                baseMat.SetFloat("_TZ_CrispEdgeStrength", spec.CrispStrength);
                                baseMat.SetFloat("_TZ_CrispEdgeThreshold", spec.CrispThreshold);
                                baseMat.SetFloat("_TZ_RcasStrength", spec.Tex2DRcasStrength);
                                baseMat.SetFloat("_TZ_MicroNormalStrength", spec.Tex2DMicroNormalStrength);
                            }
                            else
                            {
                                baseMat = new Material(lilOpaque) { name = $"BaseMat{spec.BaselineTexRes}_{p}_{m}" };
                                baseMat.SetTexture("_MainTex", downTex);
                                baseMat.SetFloat("_AsUnlit", 1f);
                            }
                            createdAssets.Add(baseMat);

                            RgbaImage gpu1024 = RenderMeshWithMaterial(baseQuad, baseMat, nativeRes);
                            double gpuMs = MeasureQuadGpuTimeMs(baseQuad, baseMat, nativeRes, warmup: 4, samples: 24);
                            QualityMetrics qm = ImageMetrics.Compute(refGpu1024, gpu1024);
                            SharpnessMetrics sm = ImageMetrics.ComputeSharpness(refGpu1024, gpu1024);
                            long baseVram = VramEstimator.EstimateTextureBytes(spec.BaselineTexRes, spec.BaselineTexRes, TextureMemoryFormat.BC7_1Bpp, mipMaps: true);

                            gpuGrid[p, colIdx] = gpu1024.ResizeBilinear(192, 192);
                            gpuSubs[p, colIdx] = $"{qm.PsnrRgbDb:F1}DB SH:{sm.SharpnessRatio:F2}";

                            string zoomPsnrStr = "—", zoomShStr = "—";
                            if (zoomRow >= 0 && refZoom != null)
                            {
                                RgbaImage z = RenderMeshWithMaterialZoom(baseQuad, baseMat, 256, zoomCenter, 0.125f);
                                QualityMetrics qz = ImageMetrics.Compute(refZoom, z);
                                SharpnessMetrics sz = ImageMetrics.ComputeSharpness(refZoom, z);
                                gpuGrid[zoomRow, colIdx] = z;
                                gpuSubs[zoomRow, colIdx] = $"{qz.PsnrRgbDb:F1}DB SH:{sz.SharpnessRatio:F2}";
                                zoomPsnrStr = $"{qz.PsnrRgbDb:F2}";
                                zoomShStr = $"{sz.SharpnessRatio:F3}";
                            }

                            BlockinessMetrics qBlk = ImageMetrics.ComputeBlockiness(refGpu1024, gpu1024);
                            string noteStr = spec.IsTex2DCrisp
                                ? $"0-Bake {(spec.CrispVersion == TexZeroCrispBoundaryVersion.V2_DualDiagLineart ? "v2" : "v1")} ({spec.BaselineTexRes}px, RCAS={spec.Tex2DRcasStrength:F2}, MN={spec.Tex2DMicroNormalStrength:F2})"
                                : $"Standard {spec.BaselineTexRes}px";
                            sb.AppendLine(
                                $"| {pLabel} | `{spec.TableName}` | {VramEstimator.BytesToKilobytes(baseVram):F0} KB | 0.0 KB | {qm.PsnrRgbDb:F2} | {qm.Ssim:F4} | {sm.SharpnessRatio:F3} | {zoomPsnrStr} | {zoomShStr} | {qBlk.BlockinessRatio4:F3} / {qBlk.BlockinessRatio8:F3} | {gpuMs:F3} | — | {noteStr} | PASS (0/0) |");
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
                        opt.CrispBoundaryVersion = spec.CrispVersion;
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
                            CrispBoundaryVersion = spec.CrispVersion,
                            CrispEdgeStrength = spec.CrispStrength,
                            CrispEdgeThreshold = spec.CrispThreshold
                        });

                        TexZeroEncodingCache.Clear();
                        double blobKb = 0.0;
                        double encodeMs = 0.0;
                        string srNote = spec.Mode.ToString();
                        Shader activeBakedShader = null;

                        bool prevDisAdapt = TexZeroPackedShaderBaker.DiagnosticDisableAdaptiveYCoCg;
                        bool prevLegacyP11 = TexZeroPackedShaderBaker.DiagnosticLegacyPhase11FxcBaseline;
                        var swBake = Stopwatch.StartNew();
                        int cnt;
                        try
                        {
                            TexZeroPackedShaderBaker.DiagnosticDisableAdaptiveYCoCg = spec.LegacyPhase11YCoCg;
                            TexZeroPackedShaderBaker.DiagnosticLegacyPhase11FxcBaseline = spec.LegacyPhase11YCoCg;
                            cnt = TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(opt);
                            swBake.Stop();
                            encodeMs = swBake.Elapsed.TotalMilliseconds;
                            tempOpt.BakedShaderCache = opt.BakedShaderCache;

                            if (cnt > 0 && opt.BakedShaderCache != null && opt.BakedShaderCache.Entries.Count > 0)
                            {
                                TexZeroBakedShaderEntry last = opt.BakedShaderCache.Entries[opt.BakedShaderCache.Entries.Count - 1];
                                activeBakedShader = last.BakedShader;
                                blobKb = last.TotalConstantBytes / 1024.0;
                                if (!string.IsNullOrEmpty(last.TileStatsSummary))
                                    srNote = last.TileStatsSummary;
                                else if (!string.IsNullOrEmpty(last.Phase9Summary))
                                    srNote = last.Phase9Summary;
                            }

                            AvatarProcessor.ProcessAvatar(avatar);
                        }
                        finally
                        {
                            TexZeroPackedShaderBaker.DiagnosticDisableAdaptiveYCoCg = prevDisAdapt;
                            TexZeroPackedShaderBaker.DiagnosticLegacyPhase11FxcBaseline = prevLegacyP11;
                        }

                        RgbaImage gpu1024Mode = RenderMeshWithMaterial(mf.sharedMesh, mr.sharedMaterial, nativeRes);
                        double gpuMsMode = MeasureQuadGpuTimeMs(mf.sharedMesh, mr.sharedMaterial, nativeRes, warmup: 4, samples: 24);
                        QualityMetrics gpuQm = ImageMetrics.Compute(refGpu1024, gpu1024Mode);
                        SharpnessMetrics gpuSm = ImageMetrics.ComputeSharpness(refGpu1024, gpu1024Mode);
                        BlockinessMetrics gpuBlk = ImageMetrics.ComputeBlockiness(refGpu1024, gpu1024Mode);

                        gpuGrid[p, colIdx] = gpu1024Mode.ResizeBilinear(192, 192);
                        gpuSubs[p, colIdx] = $"{gpuQm.PsnrRgbDb:F1}DB SH:{gpuSm.SharpnessRatio:F2}";

                        string zoomPsnr = "—", zoomSh = "—";
                        if (zoomRow >= 0 && refZoom != null)
                        {
                            RgbaImage z = RenderMeshWithMaterialZoom(mf.sharedMesh, mr.sharedMaterial, 256, zoomCenter, 0.125f);
                            QualityMetrics qz = ImageMetrics.Compute(refZoom, z);
                            SharpnessMetrics sz = ImageMetrics.ComputeSharpness(refZoom, z);
                            gpuGrid[zoomRow, colIdx] = z;
                            gpuSubs[zoomRow, colIdx] = $"{qz.PsnrRgbDb:F1}DB SH:{sz.SharpnessRatio:F2}";
                            zoomPsnr = $"{qz.PsnrRgbDb:F2}";
                            zoomSh = $"{sz.SharpnessRatio:F3}";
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
                            ? (shaderWarns == 0 ? "PASS (0/0)" : $"PASS (0/{shaderWarns}w)")
                            : $"FAIL ({shaderErrs}e/{shaderWarns}w)";

                        sb.AppendLine(
                            $"| {pLabel} | `{spec.TableName}` | **0 KB** (-100%) | {blobKb:F1} KB | {gpuQm.PsnrRgbDb:F2} | {gpuQm.Ssim:F4} | {gpuSm.SharpnessRatio:F3} | {zoomPsnr} | {zoomSh} | {gpuBlk.BlockinessRatio4:F3} / {gpuBlk.BlockinessRatio8:F3} | {gpuMsMode:F3} | {encodeMs:F1} | {srNote} | {compileStr} |");

                        UnityEngine.Object.DestroyImmediate(avatar);
                    }
                }

                sb.AppendLine();

                RgbaImage gpuSheet = SimplePngWriter.BuildComparisonGrid(rowLabels, colLabels, gpuGrid, gpuSubs, cellSize: 192);
                string gpuPngPath = Path.Combine(outputDir, "comparison_sheet_phase12_gpu.png");
                SimplePngWriter.SavePng(gpuPngPath, gpuSheet);
                Debug.Log("[TexZero Phase 12 Benchmark] Saved GPU comparison sheet: " + gpuPngPath);

                string reportPath = Path.Combine(outputDir, "benchmark_phase12_report.md");
                File.WriteAllText(reportPath, sb.ToString(), new UTF8Encoding(false));
                Debug.Log("[TexZero Phase 12 Benchmark] Saved report: " + reportPath);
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
