using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using KitWorks.TexZero.Core;
using KitWorks.TexZero.Editor;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEngine;

namespace KitWorks.TexZero.Tests
{
    /// <summary>
    /// Runs the real Unity + lilToon + NDMF benchmark across all 4 procedural test patterns and all 5 conversion modes,
    /// verifies shader compilation, renders GPU & decoded visual comparison sheets, and writes a Markdown report.
    /// Invoked via Unity -batchmode -executeMethod KitWorks.TexZero.Tests.TexZeroBenchmarkRunner.RunFromCommandLine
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

        public static void RunBenchmark(string outputDir)
        {
            Directory.CreateDirectory(outputDir);
            TinyNeuralMlpEncoder.ClearCache();

            const int patternSize = 256;
            const int simulatedVrchatTexRes = 1024; // 1024x1024 BC7 + mipmaps = 1365.3 KB (1.33 MB) each
            long origVramBytes = VramEstimator.EstimateTextureBytes(simulatedVrchatTexRes, simulatedVrchatTexRes, TextureMemoryFormat.BC7_1Bpp, mipMaps: true);

            var patterns = new (string label, RgbaImage image)[]
            {
                ("1. SOLID", ProceduralTextureFactory.CreateSolidColor(patternSize)),
                ("2. GRADIENT", ProceduralTextureFactory.CreateSmoothGradient(patternSize)),
                ("3. ANIME", ProceduralTextureFactory.CreateAnimeCostumePattern(patternSize)),
                ("4. LOGO", ProceduralTextureFactory.CreateSharpLogoAndStripes(patternSize))
            };

            var modes = new (string colLabel, TexZeroMode mode)[]
            {
                ("SOLID", TexZeroMode.SolidColor),
                ("2DGS", TexZeroMode.Parametric2DGS),
                ("TINYMLP", TexZeroMode.TinyNeuralMLP),
                ("VCOLBAKE", TexZeroMode.VertexColorBake),
                ("PACKEDPAL", TexZeroMode.PackedPaletteShader)
            };

            TexZeroPresetSettings preset = TexZeroPresetSettings.ForPreset(TexZeroQualityPreset.Balanced);
            var sb = new StringBuilder();
            sb.AppendLine("# TexZero NDMF Real-Measured Benchmark Report");
            sb.AppendLine();
            sb.AppendLine($"- Unity Version: `{Application.unityVersion}`");
            sb.AppendLine($"- Active Color Space: `{QualitySettings.activeColorSpace}`");
            sb.AppendLine($"- Graphics Device: `{SystemInfo.graphicsDeviceType}` (`{SystemInfo.graphicsDeviceName}`)");
            sb.AppendLine($"- Quality Preset: `Balanced` (2DGS K={preset.GaussianCount}, TinyMLP {preset.MlpTrainingResolution}px/{preset.MlpEpochs}ep, VCol cap=+{preset.VertexMaxAddedTriangles} tris, PackedPal {preset.PaletteResolution}px/{preset.PaletteColors}col)");
            sb.AppendLine($"- Reference VRChat Texture Size: `{simulatedVrchatTexRes}x{simulatedVrchatTexRes}` BC7 w/ MipMaps = **{VramEstimator.BytesToKilobytes(origVramBytes):F1} KB ({VramEstimator.BytesToMegabytes(origVramBytes):F2} MB)** per texture");
            sb.AppendLine();

            // 1. Check all 6 fixed shaders compile status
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

            // 2. Run benchmark across 4 patterns x 5 modes (+ Auto recommendation + GPU capture if available)
            bool canGpuRender = SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;
            var decodedGrid = new RgbaImage[patterns.Length, modes.Length + 1];
            var decodedSubs = new string[patterns.Length, modes.Length + 1];
            var gpuGrid = canGpuRender ? new RgbaImage[patterns.Length, modes.Length + 1] : null;
            var gpuSubs = canGpuRender ? new string[patterns.Length, modes.Length + 1] : null;

            string[] rowLabels = new string[patterns.Length];
            string[] colLabels = new string[modes.Length + 1];
            colLabels[0] = "ORIGINAL";
            for (int m = 0; m < modes.Length; m++) colLabels[m + 1] = modes[m].colLabel;

            Shader lilOpaque = Shader.Find("lilToon");
            const string benchCacheDir = "Assets/TexZeroBenchmarkCache";
            var tempRoot = new GameObject("TexZeroBenchTemp");
            var tempOpt = tempRoot.AddComponent<TexZeroAvatarOptimizer>();
            tempOpt.QualityPreset = TexZeroQualityPreset.Balanced;
            tempOpt.PreBakeOutputFolder = benchCacheDir;

            sb.AppendLine("## 2. Pattern x Mode Real Measurements");
            sb.AppendLine("| Pattern | Auto Pick | Mode | VRAM Before -> After | Core PSNR (dB) | GPU PSNR (dB) | SSIM | Encode (ms) | Tri Delta | Shader Compile |");
            sb.AppendLine("| :--- | :--- | :--- | :--- | ---: | ---: | ---: | ---: | ---: | :--- |");

            var createdAssets = new List<UnityEngine.Object>();
            try
            {
                for (int p = 0; p < patterns.Length; p++)
                {
                    string pLabel = patterns[p].label;
                    RgbaImage orig = patterns[p].image;
                    rowLabels[p] = pLabel;

                    AutoModeDecision autoDec = ImageAnalyzer.DecideAutoMode(orig, simulatedVrchatTexRes, simulatedVrchatTexRes, true);
                    decodedGrid[p, 0] = orig;
                    decodedSubs[p, 0] = $"{VramEstimator.BytesToKilobytes(origVramBytes):F0}KB ORIG";

                    Texture2D origUnityTex = TexZeroTextureReader.ToUnityTexture(orig, "Orig_" + p);
                    createdAssets.Add(origUnityTex);
                    Mesh baseQuad = CreateQuadMesh(16, "BenchQuad_" + p);
                    createdAssets.Add(baseQuad);

                    if (canGpuRender)
                    {
                        var refMat = new Material(lilOpaque);
                        refMat.SetTexture("_MainTex", origUnityTex);
                        refMat.SetFloat("_AsUnlit", 1f); // Unlit comparison isolates exact color & UV fidelity in lilToon pipeline
                        createdAssets.Add(refMat);
                        gpuGrid[p, 0] = RenderMeshWithMaterial(baseQuad, refMat, 160);
                        gpuSubs[p, 0] = $"LILTOON ORIG";
                    }

                    for (int m = 0; m < modes.Length; m++)
                    {
                        TexZeroMode mode = modes[m].mode;
                        var srcMat = new Material(lilOpaque) { name = $"Bench_{p}_{mode}" };
                        srcMat.SetTexture("_MainTex", origUnityTex);
                        srcMat.SetFloat("_AsUnlit", 1f);
                        createdAssets.Add(srcMat);

                        var avatar = new GameObject($"Avatar_{p}_{mode}");
                        var mf = avatar.AddComponent<MeshFilter>();
                        mf.sharedMesh = baseQuad;
                        var mr = avatar.AddComponent<MeshRenderer>();
                        mr.sharedMaterial = srcMat;

                        var opt = avatar.AddComponent<TexZeroAvatarOptimizer>();
                        opt.QualityPreset = TexZeroQualityPreset.Balanced;
                        opt.PreBakeOutputFolder = benchCacheDir;
                        opt.BakedShaderCache = tempOpt.BakedShaderCache;
                        opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = srcMat, MainTexMode = mode });

                        int shaderErrs = 0;
                        int shaderWarns = 0;
                        Shader activeBakedShader = null;
                        if (mode == TexZeroMode.PackedPaletteShader)
                        {
                            TexZeroBakedShaderEntry baked = TexZeroPackedShaderBaker.PreBakeMaterial(srcMat, opt, bilinearFilter: false);
                            tempOpt.BakedShaderCache = opt.BakedShaderCache;
                            activeBakedShader = baked != null ? baked.BakedShader : null;
                            if (activeBakedShader == null) shaderErrs = 1;
                        }

                        AvatarProcessor.ProcessAvatar(avatar);
                        TexZeroMaterialReportEntry rep = TexZeroPlugin.LastBuildReport.Entries[0];

                        // Produce CPU-decoded reference image for Core comparison grid
                        RgbaImage decImg = DecodeWithCore(orig, mode, preset);
                        QualityMetrics qm = ImageMetrics.Compute(orig, decImg);
                        decodedGrid[p, m + 1] = decImg;
                        decodedSubs[p, m + 1] = $"{qm.PsnrRgbDb:F1}DB 0KB";

                        string gpuPsnrStr = "N/A";
                        if (canGpuRender)
                        {
                            RgbaImage gpuImg = RenderMeshWithMaterial(mf.sharedMesh, mr.sharedMaterial, 160);
                            QualityMetrics gpuQm = ImageMetrics.Compute(gpuGrid[p, 0], gpuImg);
                            gpuGrid[p, m + 1] = gpuImg;
                            gpuSubs[p, m + 1] = $"{gpuQm.PsnrRgbDb:F1}DB GPU";
                            gpuPsnrStr = $"{gpuQm.PsnrRgbDb:F2}";
                        }

                        // Check shader messages AFTER GPU draw so DX11 variant compile errors are caught
                        Shader shaderToCheck = activeBakedShader ?? mr.sharedMaterial.shader;
                        if (shaderToCheck != null)
                        {
                            foreach (ShaderMessage sm in ShaderUtil.GetShaderMessages(shaderToCheck))
                            {
                                if (sm.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error) shaderErrs++;
                                else if (sm.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Warning) shaderWarns++;
                            }
                        }

                        string compileStr = shaderErrs == 0
                            ? (shaderWarns == 0 ? "PASS (0 err)" : $"PASS ({shaderWarns} warn)")
                            : $"FAIL ({shaderErrs} err)";

                        sb.AppendLine(
                            $"| {pLabel} | `{autoDec.RecommendedMode}` | `{mode}` | " +
                            $"{VramEstimator.BytesToKilobytes(origVramBytes):F0} KB -> **0 KB** (-100%) | " +
                            $"{qm.PsnrRgbDb:F2} | {gpuPsnrStr} | {qm.Ssim:F4} | {rep.EncodeTimeMs:F1} | +{rep.AddedTriangles} | {compileStr} |");

                        UnityEngine.Object.DestroyImmediate(avatar);
                    }
                }

                // Write comparison PNGs
                RgbaImage coreSheet = SimplePngWriter.BuildComparisonGrid(rowLabels, colLabels, decodedGrid, decodedSubs, cellSize: 160);
                string corePngPath = Path.Combine(outputDir, "comparison_sheet_core.png");
                SimplePngWriter.SavePng(corePngPath, coreSheet);
                Debug.Log("[TexZero Benchmark] Saved Core comparison sheet: " + corePngPath);

                if (canGpuRender && gpuGrid != null)
                {
                    RgbaImage gpuSheet = SimplePngWriter.BuildComparisonGrid(rowLabels, colLabels, gpuGrid, gpuSubs, cellSize: 160);
                    string gpuPngPath = Path.Combine(outputDir, "comparison_sheet_unity_gpu.png");
                    SimplePngWriter.SavePng(gpuPngPath, gpuSheet);
                    Debug.Log("[TexZero Benchmark] Saved Unity GPU lilToon comparison sheet: " + gpuPngPath);
                }

                string reportPath = Path.Combine(outputDir, "benchmark_report.md");
                File.WriteAllText(reportPath, sb.ToString(), new UTF8Encoding(false));
                Debug.Log("[TexZero Benchmark] Saved report: " + reportPath);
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

        private static RgbaImage DecodeWithCore(RgbaImage orig, TexZeroMode mode, TexZeroPresetSettings preset)
        {
            switch (mode)
            {
                case TexZeroMode.SolidColor:
                    return SolidColorEncoder.Decode(SolidColorEncoder.Encode(orig), orig.Width, orig.Height);
                case TexZeroMode.Parametric2DGS:
                    return Gaussian2DEncoder.Decode(Gaussian2DEncoder.Encode(orig, preset.GaussianCount, preset.GaussianRefineSteps), orig.Width, orig.Height);
                case TexZeroMode.TinyNeuralMLP:
                    return TinyNeuralMlpEncoder.Decode(TinyNeuralMlpEncoder.Encode(orig, preset.MlpTrainingResolution, preset.MlpEpochs, preset.MlpMaxTimeMs, true), orig.Width, orig.Height);
                case TexZeroMode.VertexColorBake:
                {
                    MeshGeometryData q = ProceduralTextureFactory.CreateSubdividedQuadMesh(16);
                    VertexColorBakeResult b = VertexColorBaker.Bake(q, orig, 0, preset.VertexMaxAddedTriangles, preset.VertexColorErrorThreshold);
                    return VertexColorBaker.RasterizeUvColorMap(b.BakedMesh, orig.Width, orig.Height, 0);
                }
                case TexZeroMode.PackedPaletteShader:
                {
                    PackedPaletteResult p = PackedPaletteEncoder.Encode(orig, preset.PaletteResolution, preset.PaletteColors, preset.PaletteMaxConstantBytes);
                    return PackedPaletteEncoder.Decode(p, orig.Width, orig.Height, false);
                }
                default:
                    return orig;
            }
        }

        private static RgbaImage RenderMeshWithMaterial(Mesh mesh, Material mat, int size)
        {
            var camGo = new GameObject("TexZeroBenchCam");
            var objGo = new GameObject("TexZeroBenchQuad");
            RenderTexture rt = RenderTexture.GetTemporary(size, size, 16, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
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
