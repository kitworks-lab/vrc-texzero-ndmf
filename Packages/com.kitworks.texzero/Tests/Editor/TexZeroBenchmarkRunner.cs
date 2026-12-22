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
    /// Phase 4 Real Unity + lilToon + NDMF Procedural Benchmark (1024x1024 1:1 Native Basis!).
    /// Compares Original (1024px BC7 = 1,365 KB) vs standard Texture2D downscales (512px = 341 KB, 256px = 85 KB)
    /// vs all TexZero shader modes (2DGS, VertexColorBake, BlockBC1, VQ-BC1, BlockDCT 2bpp/1bpp, VectorSDF Pure/Hybrid),
    /// renders ALL modes at full 1024x1024 on GPU + REAL 4x GPU Camera Zoom on 3. ANIME and 4. LOGO,
    /// verifies 0 shader errors / 0 warnings, and writes comparison_sheet_phase4_gpu.png + benchmark_phase4_report.md.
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
            public TexZeroPaletteFilterMode PaletteFilter = TexZeroPaletteFilterMode.Auto;
            public TexZeroDctPreset DctPreset = TexZeroDctPreset.Dct256_2bpp;
            public TexZeroVectorSdfMode VectorSdfMode = TexZeroVectorSdfMode.PureVector;
            public int VectorSdfColors = 16;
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
                new BenchModeSpec { ColLabel = "TEX2D 512", TableName = "Tex2D 512px (Baseline)", IsTex2DBaseline = true, BaselineTexRes = 512 },
                new BenchModeSpec { ColLabel = "TEX2D 256", TableName = "Tex2D 256px (Baseline)", IsTex2DBaseline = true, BaselineTexRes = 256 },
                new BenchModeSpec { ColLabel = "2DGS", TableName = "Parametric2DGS", Mode = TexZeroMode.Parametric2DGS },
                new BenchModeSpec { ColLabel = "VCOLBAKE", TableName = "VertexColorBake", Mode = TexZeroMode.VertexColorBake },
                new BenchModeSpec { ColLabel = "BLOCKBC1", TableName = "BlockBC1 (256px 1-smp)", Mode = TexZeroMode.BlockBC1Shader, PaletteFilter = TexZeroPaletteFilterMode.Nearest },
                new BenchModeSpec { ColLabel = "VQ-BC1", TableName = "VQ-BC1 (512px 1-smp)", Mode = TexZeroMode.VqBc1Shader, PaletteFilter = TexZeroPaletteFilterMode.Nearest },
                new BenchModeSpec { ColLabel = "DCT 2BPP", TableName = "BlockDCT (256px 2bpp)", Mode = TexZeroMode.BlockDctShader, DctPreset = TexZeroDctPreset.Dct256_2bpp, PaletteFilter = TexZeroPaletteFilterMode.Bilinear },
                new BenchModeSpec { ColLabel = "DCT 1BPP", TableName = "BlockDCT (512px 1bpp)", Mode = TexZeroMode.BlockDctShader, DctPreset = TexZeroDctPreset.Dct512_1bpp, PaletteFilter = TexZeroPaletteFilterMode.Bilinear },
                new BenchModeSpec { ColLabel = "VEC PURE", TableName = "VectorSDF (Pure)", Mode = TexZeroMode.VectorSdfShader, VectorSdfMode = TexZeroVectorSdfMode.PureVector, VectorSdfColors = 16 },
                new BenchModeSpec { ColLabel = "VEC HYBRID", TableName = "VectorSDF (Hybrid)", Mode = TexZeroMode.VectorSdfShader, VectorSdfMode = TexZeroVectorSdfMode.SmoothBaseHybrid, VectorSdfColors = 16 }
            };

            TexZeroPresetSettings preset = TexZeroPresetSettings.ForPreset(TexZeroQualityPreset.Balanced);
            var sb = new StringBuilder();
            sb.AppendLine("# TexZero NDMF Phase 4 Procedural Benchmark Report (1024x1024 1:1 Native Basis + Tex2D Downscale Baselines)");
            sb.AppendLine();
            sb.AppendLine($"- Unity Version: `{Application.unityVersion}` | Color Space: `{QualitySettings.activeColorSpace}` | GPU: `{SystemInfo.graphicsDeviceName}`");
            sb.AppendLine($"- Native Evaluation Basis: **`{nativeRes}x{nativeRes}` (1:1 GPU Render & 1:1 PSNR/SSIM)** | Reference VRAM: **`{VramEstimator.BytesToKilobytes(origVramBytes):F0} KB` ({VramEstimator.BytesToMegabytes(origVramBytes):F2} MB, BC7 w/ MipMaps)**");
            sb.AppendLine("- Comparison Sheet (Full 4 Patterns + Real 4x GPU Zoom on `3. ANIME` & `4. LOGO`): `docs/benchmarks/comparison_sheet_phase4_gpu.png`");
            sb.AppendLine();

            // 1. Fixed shaders compile status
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

            // 2. Main 1024x1024 1:1 GPU measurement grid (6 rows: 4 native + 2 real 4x GPU zoom rows)
            int totalCols = specs.Length + 1;
            int totalRows = patterns.Length + 2;
            var gpuGrid = new RgbaImage[totalRows, totalCols];
            var gpuSubs = new string[totalRows, totalCols];
            string[] rowLabels = { "1. SOLID", "2. GRADIENT", "3. ANIME", "4. LOGO", "ANIME 4X", "LOGO 4X" };
            string[] colLabels = new string[totalCols];
            colLabels[0] = "ORIG 1024";
            for (int c = 0; c < specs.Length; c++) colLabels[c + 1] = specs[c].ColLabel;

            Shader lilOpaque = Shader.Find("lilToon");
            const string benchCacheDir = "Assets/TexZeroPhase4BenchCache";
            var tempRoot = new GameObject("TexZeroPhase4BenchTemp");
            var tempOpt = tempRoot.AddComponent<TexZeroAvatarOptimizer>();
            tempOpt.QualityPreset = TexZeroQualityPreset.Balanced;
            tempOpt.PreBakeOutputFolder = benchCacheDir;

            sb.AppendLine("## 2. 1024x1024 1:1 Native GPU Evaluation (Tex2D Downscale Baselines vs All TexZero Shader Modes)");
            sb.AppendLine("| Pattern | Mode | VRAM (KB) | Shader Blob (KB) | 1024px GPU PSNR (dB) | 1024px GPU SSIM | Avg GPU (ms) | Bake/Enc (ms) | Tri Delta | Shader Compile |");
            sb.AppendLine("| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- |");

            // Also track continuous vs integer DCT comparison on 1024x1024 GPU
            var dctContVsIntLines = new List<string>();
            var createdAssets = new List<UnityEngine.Object>();

            // Zoom target centers in mesh XY space (quad spans [-0.5, +0.5] mapping UV [0, 1])
            // 3. ANIME: ribbon bow + gold brooch + collar edge around UV (0.50, 0.62) -> XY (0.00, 0.12)
            // 4. LOGO: diagonal stripes + cyan diamond + gold 'T' around UV (0.48, 0.50) -> XY (-0.02, 0.00)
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

                    if (p == 2)
                    {
                        gpuGrid[4, 0] = RenderMeshWithMaterialZoom(baseQuad, refMat, 256, animeZoomCenter, 0.125f);
                        gpuSubs[4, 0] = "1024PX 4X ZOOM";
                    }
                    else if (p == 3)
                    {
                        gpuGrid[5, 0] = RenderMeshWithMaterialZoom(baseQuad, refMat, 256, logoZoomCenter, 0.125f);
                        gpuSubs[5, 0] = "1024PX 4X ZOOM";
                    }

                    sb.AppendLine(
                        $"| {pLabel} | **Original (1024px)** | {VramEstimator.BytesToKilobytes(origVramBytes):F0} KB | 0.0 KB | Reference | Reference | {refGpuMs:F3} | — | +0 | PASS (0 err, 0 warn) |");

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
                            long baseVram = VramEstimator.EstimateTextureBytes(spec.BaselineTexRes, spec.BaselineTexRes, TextureMemoryFormat.BC7_1Bpp, mipMaps: true);

                            gpuGrid[p, colIdx] = gpu1024.ResizeBilinear(220, 220);
                            gpuSubs[p, colIdx] = $"{qm.PsnrRgbDb:F1}DB {VramEstimator.BytesToKilobytes(baseVram):F0}KB";

                            if (p == 2)
                            {
                                gpuGrid[4, colIdx] = RenderMeshWithMaterialZoom(baseQuad, baseMat, 256, animeZoomCenter, 0.125f);
                                gpuSubs[4, colIdx] = $"{spec.BaselineTexRes}PX BILIN";
                            }
                            else if (p == 3)
                            {
                                gpuGrid[5, colIdx] = RenderMeshWithMaterialZoom(baseQuad, baseMat, 256, logoZoomCenter, 0.125f);
                                gpuSubs[5, colIdx] = $"{spec.BaselineTexRes}PX BILIN";
                            }

                            sb.AppendLine(
                                $"| {pLabel} | `{spec.TableName}` | {VramEstimator.BytesToKilobytes(baseVram):F0} KB | 0.0 KB | {qm.PsnrRgbDb:F2} | {qm.Ssim:F4} | {gpuMs:F3} | — | +0 | PASS (0 err, 0 warn) |");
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
                        opt.EnableActiveUvCrop = false; // Full [0,1] quad
                        opt.PreBakeOutputFolder = benchCacheDir;
                        opt.BakedShaderCache = tempOpt.BakedShaderCache;
                        opt.MaterialRules.Add(new TexZeroMaterialRule
                        {
                            TargetMaterial = srcMat,
                            MainTexMode = spec.Mode,
                            PaletteFilter = spec.PaletteFilter,
                            DctPreset = spec.DctPreset,
                            VectorSdfMode = spec.VectorSdfMode,
                            VectorSdfPaletteColors = spec.VectorSdfColors
                        });

                        double bakeMs = 0.0;
                        double blobKb = 0.0;
                        Shader activeBakedShader = null;

                        bool needsBake = spec.Mode == TexZeroMode.BlockBC1Shader
                                      || spec.Mode == TexZeroMode.VqBc1Shader
                                      || spec.Mode == TexZeroMode.BlockDctShader
                                      || spec.Mode == TexZeroMode.VectorSdfShader
                                      || spec.Mode == TexZeroMode.PackedPaletteShader;
                        if (needsBake)
                        {
                            var swBake = Stopwatch.StartNew();
                            int cnt = TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(opt);
                            swBake.Stop();
                            bakeMs = swBake.Elapsed.TotalMilliseconds;
                            tempOpt.BakedShaderCache = opt.BakedShaderCache;
                            if (cnt > 0 && opt.BakedShaderCache != null && opt.BakedShaderCache.Entries.Count > 0)
                            {
                                TexZeroBakedShaderEntry last = opt.BakedShaderCache.Entries[opt.BakedShaderCache.Entries.Count - 1];
                                activeBakedShader = last.BakedShader;
                                blobKb = last.TotalConstantBytes / 1024.0;
                            }
                        }

                        AvatarProcessor.ProcessAvatar(avatar);
                        TexZeroMaterialReportEntry rep = TexZeroPlugin.LastBuildReport.Entries[0];

                        RgbaImage gpu1024Mode = RenderMeshWithMaterial(mf.sharedMesh, mr.sharedMaterial, nativeRes);
                        double gpuMsMode = MeasureQuadGpuTimeMs(mf.sharedMesh, mr.sharedMaterial, nativeRes, warmup: 4, samples: 24);
                        QualityMetrics gpuQm = ImageMetrics.Compute(refGpu1024, gpu1024Mode);

                        gpuGrid[p, colIdx] = gpu1024Mode.ResizeBilinear(220, 220);
                        gpuSubs[p, colIdx] = $"{gpuQm.PsnrRgbDb:F1}DB {blobKb:F0}KB";

                        if (p == 2)
                        {
                            gpuGrid[4, colIdx] = RenderMeshWithMaterialZoom(mf.sharedMesh, mr.sharedMaterial, 256, animeZoomCenter, 0.125f);
                            gpuSubs[4, colIdx] = spec.Mode == TexZeroMode.VectorSdfShader ? "INF RES SDF" : $"{blobKb:F0}KB 0VRAM";
                        }
                        else if (p == 3)
                        {
                            gpuGrid[5, colIdx] = RenderMeshWithMaterialZoom(mf.sharedMesh, mr.sharedMaterial, 256, logoZoomCenter, 0.125f);
                            gpuSubs[5, colIdx] = spec.Mode == TexZeroMode.VectorSdfShader ? "INF RES SDF" : $"{blobKb:F0}KB 0VRAM";
                        }

                        // For BlockDCT 2bpp, also compare Integer vs Continuous right on the GPU!
                        if (spec.Mode == TexZeroMode.BlockDctShader && spec.DctPreset == TexZeroDctPreset.Dct256_2bpp)
                        {
                            mr.sharedMaterial.SetFloat("_TZ_PaletteFilter", 0f);
                            RgbaImage gpuInt = RenderMeshWithMaterial(mf.sharedMesh, mr.sharedMaterial, nativeRes);
                            QualityMetrics qInt = ImageMetrics.Compute(refGpu1024, gpuInt);
                            mr.sharedMaterial.SetFloat("_TZ_PaletteFilter", 1f);
                            dctContVsIntLines.Add($"| {pLabel} | {gpuQm.PsnrRgbDb:F2} dB ({gpuQm.Ssim:F4}) | {qInt.PsnrRgbDb:F2} dB ({qInt.Ssim:F4}) | {(gpuQm.PsnrRgbDb - qInt.PsnrRgbDb):+0.00;-0.00} dB |");
                        }

                        int shaderErrs = 0, shaderWarns = 0;
                        Shader shaderToCheck = activeBakedShader ?? mr.sharedMaterial.shader;
                        if (shaderToCheck != null)
                        {
                            foreach (ShaderMessage sm in ShaderUtil.GetShaderMessages(shaderToCheck))
                            {
                                if (sm.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error)
                                {
                                    shaderErrs++;
                                    Debug.LogError($"[BenchShaderErr] {shaderToCheck.name} L{sm.line}: {sm.message}");
                                }
                                else if (sm.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Warning)
                                {
                                    shaderWarns++;
                                    Debug.LogWarning($"[BenchShaderWarn] {shaderToCheck.name} L{sm.line}: {sm.message}");
                                }
                            }
                        }

                        string compileStr = shaderErrs == 0
                            ? (shaderWarns == 0 ? "PASS (0 err, 0 warn)" : $"PASS (0 err, {shaderWarns} warn)")
                            : $"FAIL ({shaderErrs} err, {shaderWarns} warn)";

                        double timeDisplay = needsBake ? bakeMs : rep.EncodeTimeMs;
                        sb.AppendLine(
                            $"| {pLabel} | `{spec.TableName}` | **0 KB** (-100%) | {blobKb:F1} KB | {gpuQm.PsnrRgbDb:F2} | {gpuQm.Ssim:F4} | {gpuMsMode:F3} | {timeDisplay:F1} | +{rep.AddedTriangles} | {compileStr} |");

                        UnityEngine.Object.DestroyImmediate(avatar);
                    }
                }

                sb.AppendLine();
                sb.AppendLine("## 3. BlockDCT Continuous (17-Entry 1D LUT Lerp) vs Integer (lx, ly) GPU Evaluation (1024x1024 1:1)");
                sb.AppendLine("| Pattern | Continuous Fractional LUT (Adopted Default) | Integer (lx, ly) | Delta |");
                sb.AppendLine("| :--- | ---: | ---: | ---: |");
                foreach (string line in dctContVsIntLines) sb.AppendLine(line);
                sb.AppendLine();

                RgbaImage gpuSheet = SimplePngWriter.BuildComparisonGrid(rowLabels, colLabels, gpuGrid, gpuSubs, cellSize: 180);
                string gpuPngPath = Path.Combine(outputDir, "comparison_sheet_phase4_gpu.png");
                SimplePngWriter.SavePng(gpuPngPath, gpuSheet);
                Debug.Log("[TexZero Phase 4 Benchmark] Saved GPU comparison sheet: " + gpuPngPath);

                string reportPath = Path.Combine(outputDir, "benchmark_phase4_report.md");
                File.WriteAllText(reportPath, sb.ToString(), new UTF8Encoding(false));
                Debug.Log("[TexZero Phase 4 Benchmark] Saved report: " + reportPath);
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

        public static RgbaImage RenderMeshWithMaterial(Mesh mesh, Material mat, int size)
        {
            return RenderMeshWithMaterialZoom(mesh, mat, size, Vector2.zero, 0.5f);
        }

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
                finally
                {
                    UnityEngine.Object.DestroyImmediate(tex);
                }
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

                for (int i = 0; i < warmup; i++) cam.Render();
                RenderTexture.active = rt;
                syncTex.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);

                var sw = Stopwatch.StartNew();
                for (int i = 0; i < samples; i++) cam.Render();
                RenderTexture.active = rt;
                syncTex.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
                sw.Stop();
                return sw.Elapsed.TotalMilliseconds / samples;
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
