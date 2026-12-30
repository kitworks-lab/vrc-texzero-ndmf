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
    /// Phase 19 Empirical GPU UV Repack + Full GPU Benchmark Suite (RTX 3090 Ti):
    ///   1. RunProceduralUvRepack2048FromCommandLine:
    ///      Synthetic 2048x2048 multi-island UV seam & dilation CPU vs GPU parity + multi-slot secondary comparison
    ///      -> docs/benchmarks/comparison_sheet_phase19_gpu_uvrepack.png + JSON summary
    ///   2. RunManukaPhase19FromCommandLine:
    ///      MANUKA 3D 5 materials x 5 budgets x 3 backends (CPU vs Phase 18 GPU Enc Only vs Phase 19 Full GPU) same-session
    ///      -> local Benchmarks/manuka_phase19_full_gpu.png + Benchmarks/manuka_phase19_full_gpu.json
    ///   3. RunChocolatKaihenPhase19FromCommandLine:
    ///      Chocolat_kaihen (Real MA 1.18.7 + Real AAO 1.9.22) Phase 19 Full GPU Verification
    ///      -> local Benchmarks/chocolat_kaihen_phase19_full_gpu.png + Benchmarks/chocolat_kaihen_phase19_full_gpu.json
    /// </summary>
    public static class TexZeroPhase19BenchmarkRunner
    {
        private const string DefaultManukaPrefab = "Assets/ThirdParty_LocalOnly/MANUKA/Prefab/MANUKA_lilToon.prefab";
        private const string DefaultChocolatKaihenPrefab = "Assets/Amatousagi/Chocolat/Kaihen_prefab/Chocolat_kaihen.prefab";

        // =========================================================================================
        // 1. 2048x2048 Procedural Multi-Island UV Seam & Repack CPU vs GPU Comparison Sheet
        // =========================================================================================
        [Serializable]
        public sealed class ProcUvRowMetrics
        {
            public string Scenario;
            public int IslandCount;
            public int TriangleCount;
            public double CpuMs;
            public double GpuMs;
            public double Speedup;
            public double Full2048PsnrDb;
            public double Full2048Ssim;
            public int DarkSeamOutliers;
            public bool BitExact;
            public double MultiSlotCpuMs;
            public double MultiSlotGpuMs;
            public double MultiSlotSpeedup;
            public double SecNormal256PsnrDb;
            public double SecMask256PsnrDb;
        }

        [Serializable]
        public sealed class ProcUvPayload
        {
            public string UnityVersion;
            public string GpuName;
            public List<ProcUvRowMetrics> Rows = new List<ProcUvRowMetrics>();
        }

        public static void RunProceduralUvRepack2048FromCommandLine()
        {
            string pngOut = Environment.GetEnvironmentVariable("TEXZERO_P19_PROC_PNG");
            if (string.IsNullOrEmpty(pngOut)) pngOut = Path.GetFullPath("docs/benchmarks/comparison_sheet_phase19_gpu_uvrepack.png");

            string jsonOut = Environment.GetEnvironmentVariable("TEXZERO_P19_PROC_JSON");
            if (string.IsNullOrEmpty(jsonOut)) jsonOut = Path.GetFullPath("Benchmarks/p19_proc_uvrepack.json");

            RunProceduralUvRepack2048(pngOut, jsonOut);
        }

        public static void RunProceduralUvRepack2048(string pngOutPath, string jsonOutPath)
        {
            ITexZeroGpuAccelerator gpu = UnityComputeGpuAccelerator.Instance;
            if (!gpu.IsAvailable)
                throw new InvalidOperationException("GPU Compute Accelerator unavailable: " + gpu.UnavailableReason);

            // Warm up UV Repack ComputeShader pipeline once before timing
            {
                RgbaImage warmImg = ProceduralTextureFactory.CreatePlaidPattern(256);
                List<UvSubmeshInput> warmSub = BuildProceduralMultiIslandMesh(16, 4);
                UvRepackLayout warmLay = UvImportanceRepacker.ComputeLayout(warmSub, warmImg, targetResolution: 256, padding: 6);
                UvImportanceRepacker.ResampleRepackedImage(warmLay, warmSub, warmImg, gpu);
            }

            var scenarios = new (string name, string rowLabel, RgbaImage src2048, int islandGrid, int subdivPerIsland)[]
            {
                ("1. HIGH-CONTRAST 16-ISLAND", "16-ISLAND 2048", MakeBrightHighContrastPattern(2048), 4, 8),
                ("2. ANIME COSTUME 36-ISLAND", "ANIME 36-ISL", MakeBrightAnimePattern(2048), 6, 6),
                ("3. PLAID DIAGONAL 64-ISLAND", "PLAID 64-ISL", MakeBrightPlaidPattern(2048), 8, 5),
                ("4. FINE HAIR 144-ISLAND", "HAIR 144-ISL", MakeBrightHairPattern(2048), 12, 4)
            };

            RgbaImage secNorm512 = MakeSyntheticNormal512();
            RgbaImage secMask512 = ProceduralTextureFactory.CreateSmoothGradient(512);
            RgbaImage secEmi512 = ProceduralTextureFactory.CreateSharpLogoAndStripes(512);

            string[] rowLabels = new string[scenarios.Length];
            string[] colLabels = { "CPU 2048", "GPU 2048", "DIFF X16", "CPU SEAM 4X", "GPU SEAM 4X" };
            var cells = new RgbaImage[scenarios.Length, 5];
            var subs = new string[scenarios.Length, 5];
            var payload = new ProcUvPayload
            {
                UnityVersion = Application.unityVersion,
                GpuName = SystemInfo.graphicsDeviceName
            };

            for (int s = 0; s < scenarios.Length; s++)
            {
                var sc = scenarios[s];
                rowLabels[s] = sc.rowLabel;
                List<UvSubmeshInput> submeshes = BuildProceduralMultiIslandMesh(sc.islandGrid * sc.islandGrid, sc.subdivPerIsland);
                UvRepackLayout layout = UvImportanceRepacker.ComputeLayout(submeshes, sc.src2048, targetResolution: 2048, padding: 12);
                int triCount = layout.RepackedTriangleUvs.Count / 3;

                // Symmetrical GC before timing CPU vs GPU
                GC.Collect(); GC.WaitForPendingFinalizers();
                var swCpu = Stopwatch.StartNew();
                RgbaImage cpuAtlas = UvImportanceRepacker.ResampleRepackedImage(layout, submeshes, sc.src2048);
                swCpu.Stop();

                GC.Collect(); GC.WaitForPendingFinalizers();
                var swGpu = Stopwatch.StartNew();
                RgbaImage gpuAtlas1 = UvImportanceRepacker.ResampleRepackedImage(layout, submeshes, sc.src2048, gpu);
                swGpu.Stop();

                RgbaImage gpuAtlas2 = UvImportanceRepacker.ResampleRepackedImage(layout, submeshes, sc.src2048, gpu);
                bool bitExact = true;
                for (int i = 0; i < gpuAtlas1.Pixels.Length; i++)
                {
                    if (gpuAtlas1.Pixels[i] != gpuAtlas2.Pixels[i]) { bitExact = false; break; }
                }

                QualityMetrics qFull = ImageMetrics.Compute(cpuAtlas, gpuAtlas1);
                int darkOutliers = CountDarkSeamOutliers(gpuAtlas1, layout);

                // Multi-slot 4-slot benchmark (Main 2048 + Normal 256 + Emission 256 + Mask 256)
                GC.Collect(); GC.WaitForPendingFinalizers();
                var swMsCpu = Stopwatch.StartNew();
                RgbaImage cMain = UvImportanceRepacker.ResampleRepackedImage(layout, submeshes, sc.src2048);
                RgbaImage cNorm = UvImportanceRepacker.ResampleRepackedImage(layout, submeshes, secNorm512).ResizeBilinear(256, 256);
                RgbaImage cEmi = UvImportanceRepacker.ResampleRepackedImage(layout, submeshes, secEmi512).ResizeBilinear(256, 256);
                RgbaImage cMask = UvImportanceRepacker.ResampleRepackedImage(layout, submeshes, secMask512).ResizeBilinear(256, 256);
                swMsCpu.Stop();

                GC.Collect(); GC.WaitForPendingFinalizers();
                var swMsGpu = Stopwatch.StartNew();
                RgbaImage gNorm, gMask;
                using (UvRepackGpuSession sess = UvImportanceRepacker.CreateGpuRepackSession(layout, submeshes, gpu))
                {
                    sess.ResampleSlot(sc.src2048);
                    gNorm = sess.ResampleSlot(secNorm512, outputResolution: 256);
                    sess.ResampleSlot(secEmi512, outputResolution: 256);
                    gMask = sess.ResampleSlot(secMask512, outputResolution: 256);
                }
                swMsGpu.Stop();

                QualityMetrics qNorm = ImageMetrics.Compute(cNorm, gNorm);
                QualityMetrics qMask = ImageMetrics.Compute(cMask, gMask);

                double spSingle = swCpu.Elapsed.TotalMilliseconds / Math.Max(0.1, swGpu.Elapsed.TotalMilliseconds);
                double spMulti = swMsCpu.Elapsed.TotalMilliseconds / Math.Max(0.1, swMsGpu.Elapsed.TotalMilliseconds);

                // Pick seam crop centered on the boundary of the largest non-solid island
                UvRepackedIsland focusIsl = layout.Islands[0];
                for (int i = 0; i < layout.Islands.Count; i++)
                {
                    if (!layout.Islands[i].IsSolid && layout.Islands[i].DstW * layout.Islands[i].DstH > focusIsl.DstW * focusIsl.DstH)
                        focusIsl = layout.Islands[i];
                }
                int cropX = Math.Max(0, Math.Min(2048 - 256, focusIsl.DstX + focusIsl.DstW - 128));
                int cropY = Math.Max(0, Math.Min(2048 - 256, focusIsl.DstY + focusIsl.DstH / 2 - 128));

                cells[s, 0] = cpuAtlas.ResizeBilinear(256, 256);
                cells[s, 1] = gpuAtlas1.ResizeBilinear(256, 256);
                cells[s, 2] = BuildAmplifiedDiff(cpuAtlas, gpuAtlas1, 16f).ResizeBilinear(256, 256);
                cells[s, 3] = CropRegion(cpuAtlas, cropX, cropY, 256, 256);
                cells[s, 4] = CropRegion(gpuAtlas1, cropX, cropY, 256, 256);

                subs[s, 0] = $"{swCpu.Elapsed.TotalMilliseconds:F0}MS 4SL:{swMsCpu.Elapsed.TotalMilliseconds:F0}MS";
                subs[s, 1] = $"{swGpu.Elapsed.TotalMilliseconds:F0}MS ({spSingle:F1}X) 4SL:{spMulti:F1}X";
                subs[s, 2] = $"PSNR:{qFull.PsnrRgbDb:F1}DB {(bitExact ? "EXACT" : "DIFF")}";
                subs[s, 3] = $"SEAM CROP CPU";
                subs[s, 4] = $"SEAM GPU DARK:{darkOutliers}";

                payload.Rows.Add(new ProcUvRowMetrics
                {
                    Scenario = sc.name,
                    IslandCount = layout.IslandCount,
                    TriangleCount = triCount,
                    CpuMs = swCpu.Elapsed.TotalMilliseconds,
                    GpuMs = swGpu.Elapsed.TotalMilliseconds,
                    Speedup = spSingle,
                    Full2048PsnrDb = qFull.PsnrRgbDb,
                    Full2048Ssim = qFull.Ssim,
                    DarkSeamOutliers = darkOutliers,
                    BitExact = bitExact,
                    MultiSlotCpuMs = swMsCpu.Elapsed.TotalMilliseconds,
                    MultiSlotGpuMs = swMsGpu.Elapsed.TotalMilliseconds,
                    MultiSlotSpeedup = spMulti,
                    SecNormal256PsnrDb = qNorm.PsnrRgbDb,
                    SecMask256PsnrDb = qMask.PsnrRgbDb
                });

                Debug.Log($"[Phase 19 Proc UV | {sc.name}] islands={layout.IslandCount} tris={triCount} | 1-Slot: CPU={swCpu.Elapsed.TotalMilliseconds:F1}ms -> GPU={swGpu.Elapsed.TotalMilliseconds:F1}ms ({spSingle:F2}x) | 4-Slot: CPU={swMsCpu.Elapsed.TotalMilliseconds:F1}ms -> GPU={swMsGpu.Elapsed.TotalMilliseconds:F1}ms ({spMulti:F2}x) | PSNR={qFull.PsnrRgbDb:F2}dB SSIM={qFull.Ssim:F6} | Norm256={qNorm.PsnrRgbDb:F2}dB Mask256={qMask.PsnrRgbDb:F2}dB | Dark={darkOutliers} | Exact={bitExact}");
            }

            string pngDir = Path.GetDirectoryName(pngOutPath);
            if (!string.IsNullOrEmpty(pngDir)) Directory.CreateDirectory(pngDir);
            RgbaImage sheet = SimplePngWriter.BuildComparisonGrid(rowLabels, colLabels, cells, subs, cellSize: 256);
            SimplePngWriter.SavePng(pngOutPath, sheet);
            Debug.Log("[Phase 19 Procedural UV] Saved PNG: " + pngOutPath);

            string jsonDir = Path.GetDirectoryName(jsonOutPath);
            if (!string.IsNullOrEmpty(jsonDir)) Directory.CreateDirectory(jsonDir);
            File.WriteAllText(jsonOutPath, JsonUtility.ToJson(payload, true), new UTF8Encoding(false));
            Debug.Log("[Phase 19 Procedural UV] Saved JSON: " + jsonOutPath);
        }

        // =========================================================================================
        // 2. MANUKA 3D Same-Session CPU vs Phase 18 (GPU Enc Only) vs Phase 19 (Full GPU)
        // =========================================================================================
        [Serializable]
        public sealed class ManukaP19ColMetrics
        {
            public string Label;
            public string ColHeader;
            public string TierTag; // "CPU", "P18", "P19"
            public string ConditionTag;
            public string BackendName;
            public bool UsedGpuCompute;
            public bool UsedGpuUvRepack;
            public long UniqueGpuVramBytes;
            public long ProfilerRuntimeTexBytes;
            public int UniqueTextureCount;
            public int ActiveTriangles;
            public int TotalBlendShapes;
            public int ShaderErrors;
            public int ShaderWarnings;
            public double AvgGpuFrameMs;
            public double ColdEncodeMs;
            public double TotalProcessMs;
            public double ReadMs;
            public double UvRepackMs;
            public double AvqMs;
            public double YCoCgMs;
            public double SecMs;
            public double PackMs;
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
            public bool BitExactRepeatCheck;
            public List<string> MaterialNotes = new List<string>();
            [NonSerialized] public RgbaImage[] Shots;
        }

        [Serializable]
        public sealed class ManukaP19Payload
        {
            public string UnityVersion;
            public string GpuName;
            public string ColorSpace;
            public List<ManukaP19ColMetrics> Columns = new List<ManukaP19ColMetrics>();
        }

        public static void RunManukaPhase19FromCommandLine()
        {
            string prefabPath = Environment.GetEnvironmentVariable("TEXZERO_AVATAR_PREFAB");
            if (string.IsNullOrEmpty(prefabPath)) prefabPath = DefaultManukaPrefab;

            string pngOut = Environment.GetEnvironmentVariable("TEXZERO_P19_MANUKA_PNG");
            if (string.IsNullOrEmpty(pngOut)) pngOut = Path.GetFullPath("Benchmarks/manuka_phase19_full_gpu.png");

            string jsonOut = Environment.GetEnvironmentVariable("TEXZERO_P19_MANUKA_JSON");
            if (string.IsNullOrEmpty(jsonOut)) jsonOut = Path.GetFullPath("Benchmarks/manuka_phase19_full_gpu.json");

            RunManukaPhase19(prefabPath, pngOut, jsonOut);
        }

        public static void RunManukaPhase19(string prefabAssetPath, string pngOutPath, string jsonOutPath)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabAssetPath);
            if (prefab == null)
                throw new FileNotFoundException("MANUKA prefab not found: " + prefabAssetPath);

            GameObject keyGo = null, fillGo = null;
            try
            {
                SetupStudioLights(out keyGo, out fillGo);

                // Warm up all 4 GPU ComputeShaders once before timed runs
                if (UnityComputeGpuAccelerator.Instance.IsAvailable)
                {
                    RgbaImage warm = ProceduralTextureFactory.CreatePlaidPattern(256);
                    List<UvSubmeshInput> wSub = BuildProceduralMultiIslandMesh(4, 2);
                    UvRepackLayout wLay = UvImportanceRepacker.ComputeLayout(wSub, warm, targetResolution: 256, padding: 6);
                    UvImportanceRepacker.ResampleRepackedImage(wLay, wSub, warm, UnityComputeGpuAccelerator.Instance);
                    AdaptiveVqBc1Encoder.Encode(warm, 128, 61440, gpuAccelerator: UnityComputeGpuAccelerator.Instance);
                    YCoCgResidualEncoder.Encode(warm, 64, 64, 64, 61440, gpuAccelerator: UnityComputeGpuAccelerator.Instance);
                }

                Action<TexZeroAvatarOptimizer, TexZeroDataTexBudget, TexZeroMaxSourceResolution, TexZeroEncodingBackend> cfgDataTex = (opt, budget, maxRes, backend) =>
                {
                    opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                    opt.QualityPreset = TexZeroQualityPreset.Balanced;
                    opt.DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
                    opt.DataTexBudget = budget;
                    opt.DataTexMaxSourceResolution = maxRes;
                    opt.EncodingBackend = backend;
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

                var budgets = new (string condTag, string shortTag, TexZeroDataTexBudget budget, TexZeroMaxSourceResolution maxRes)[]
                {
                    ("60KB (1024)", "60K", TexZeroDataTexBudget.Budget60KB, TexZeroMaxSourceResolution.Max1024),
                    ("128KB (1024)", "128K", TexZeroDataTexBudget.Budget128KB, TexZeroMaxSourceResolution.Max1024),
                    ("256KB (1024)", "256K1", TexZeroDataTexBudget.Budget256KB, TexZeroMaxSourceResolution.Max1024),
                    ("256KB (2048 L3)", "256L3", TexZeroDataTexBudget.Budget256KB, TexZeroMaxSourceResolution.Max2048),
                    ("512KB (2048 L3)", "512L3", TexZeroDataTexBudget.Budget512KB, TexZeroMaxSourceResolution.Max2048)
                };

                var cols = new List<ManukaP19ColMetrics>
                {
                    CaptureManukaColumn(prefab, "0. Original (2048px, 40.00 MB)", "ORIG 40MB", "ORIG", "Original", false, null, checkBitExactRepeat: false)
                };

                for (int b = 0; b < budgets.Length; b++)
                {
                    var sp = budgets[b];
                    cols.Add(CaptureManukaColumn(prefab, $"{sp.condTag} CPU", $"{sp.shortTag} CPU", "CPU", sp.condTag, disableGpuUv: true,
                        o => cfgDataTex(o, sp.budget, sp.maxRes, TexZeroEncodingBackend.CpuDeterministic), checkBitExactRepeat: false));
                    cols.Add(CaptureManukaColumn(prefab, $"{sp.condTag} P18 GPU-Enc", $"{sp.shortTag} P18", "P18", sp.condTag, disableGpuUv: true,
                        o => cfgDataTex(o, sp.budget, sp.maxRes, TexZeroEncodingBackend.GpuCompute), checkBitExactRepeat: false));
                    cols.Add(CaptureManukaColumn(prefab, $"{sp.condTag} P19 Full-GPU", $"{sp.shortTag} P19", "P19", sp.condTag, disableGpuUv: false,
                        o => cfgDataTex(o, sp.budget, sp.maxRes, TexZeroEncodingBackend.GpuCompute), checkBitExactRepeat: (b == budgets.Length - 1)));
                }

                ManukaP19ColMetrics orig = cols[0];
                for (int i = 1; i < cols.Count; i++)
                    ComputeManukaQualityAgainst(orig, cols[i]);

                // Visual sheet: ORIG, 128K P18, 128K P19, 256L3 P18, 256L3 P19, 512L3 CPU, 512L3 P18, 512L3 P19
                // Indices: 0=ORIG, [1,2,3]=60K, [4,5,6]=128K, [7,8,9]=256K1, [10,11,12]=256L3, [13,14,15]=512L3
                int[] sheetIndices = { 0, 5, 6, 11, 12, 13, 14, 15 };
                string[] rowLabels = { "FULL BODY", "UPPER BODY", "FACE CLOSEUP", "EYE ZOOM", "SLEEVE ZOOM" };
                string[] colHeaders = new string[sheetIndices.Length];
                var cells = new RgbaImage[5, sheetIndices.Length];
                var subs = new string[5, sheetIndices.Length];

                for (int sc = 0; sc < sheetIndices.Length; sc++)
                {
                    ManukaP19ColMetrics m = cols[sheetIndices[sc]];
                    colHeaders[sc] = m.ColHeader;
                    for (int r = 0; r < 5; r++) cells[r, sc] = m.Shots[r];
                    double mb = VramEstimator.BytesToMegabytes(m.UniqueGpuVramBytes);
                    if (sc == 0)
                    {
                        subs[0, sc] = $"{mb:F2}MB {m.AvgGpuFrameMs:F2}MS";
                        subs[1, sc] = "ORIG REFERENCE";
                        subs[2, sc] = $"BS:{m.TotalBlendShapes}";
                        subs[3, sc] = "REF SH:1.00";
                        subs[4, sc] = "REF SH:1.00";
                    }
                    else
                    {
                        subs[0, sc] = $"{mb:F2}MB UV:{m.UvRepackMs:F0}MS";
                        subs[1, sc] = $"ENC:{m.ColdEncodeMs / 1000.0:F2}S {m.UpperPsnrDb:F1}DB";
                        subs[2, sc] = $"FC:{m.FacePsnrDb:F1}DB {m.FaceSsim:F3}";
                        subs[3, sc] = $"EYE:{m.EyePsnrDb:F1}DB SH:{m.EyeSharpnessRatio:F2}";
                        subs[4, sc] = $"SLV:{m.SleevePsnrDb:F1}DB SH:{m.SleeveSharpnessRatio:F2}";
                    }
                }

                string pngDir = Path.GetDirectoryName(pngOutPath);
                if (!string.IsNullOrEmpty(pngDir)) Directory.CreateDirectory(pngDir);
                RgbaImage sheet = SimplePngWriter.BuildComparisonGrid(rowLabels, colHeaders, cells, subs, cellSize: 384);
                SimplePngWriter.SavePng(pngOutPath, sheet);
                Debug.Log("[Phase 19 MANUKA] Saved comparison PNG: " + pngOutPath);

                var payload = new ManukaP19Payload
                {
                    UnityVersion = Application.unityVersion,
                    GpuName = SystemInfo.graphicsDeviceName,
                    ColorSpace = QualitySettings.activeColorSpace.ToString(),
                    Columns = cols
                };
                string jsonDir = Path.GetDirectoryName(jsonOutPath);
                if (!string.IsNullOrEmpty(jsonDir)) Directory.CreateDirectory(jsonDir);
                File.WriteAllText(jsonOutPath, JsonUtility.ToJson(payload, true), new UTF8Encoding(false));
                Debug.Log("[Phase 19 MANUKA] Saved metrics JSON: " + jsonOutPath);
            }
            finally
            {
                UvImportanceRepacker.DiagnosticDisableGpuUvRepack = false;
                if (keyGo != null) UnityEngine.Object.DestroyImmediate(keyGo);
                if (fillGo != null) UnityEngine.Object.DestroyImmediate(fillGo);
            }
        }

        // =========================================================================================
        // 3. Chocolat_kaihen (Real MA 1.18.7 + Real AAO 1.9.22) Phase 19 Full GPU Verification
        // =========================================================================================
        [Serializable]
        public sealed class ChocolatP19ColMetrics
        {
            public string Label;
            public string ColHeader;
            public string BackendName;
            public bool UsedGpuCompute;
            public bool UsedGpuUvRepack;
            public long OrigVramBytes;
            public long FinalVramBytes;
            public int ConvertedCount;
            public int ShaderErrors;
            public int ShaderWarnings;
            public int MipWarnings;
            public int AaoWarnings;
            public int BlendShapes;
            public double ColdEncodeMs;
            public double TotalProcessMs;
            public double ReadMs, UvRepackMs, AvqMs, YCoCgMs, SecMs, PackMs;
            public double FullPsnrDb, FullSsim;
            public double FacePsnrDb, FaceSsim;
            public double CheekPsnrDb, CheekSsim;
            public double EyePsnrDb, EyeSsim;
            public double FaceUvR4;
            public double CheekMeanR, CheekMeanG, CheekMeanB;
            public double CheekWarmthDeltaGb;
            [NonSerialized] public RgbaImage[] Shots;
        }

        [Serializable]
        public sealed class ChocolatP19Payload
        {
            public string UnityVersion;
            public string GpuName;
            public string PrefabPath;
            public List<ChocolatP19ColMetrics> Columns = new List<ChocolatP19ColMetrics>();
        }

        public static void RunChocolatKaihenPhase19FromCommandLine()
        {
            string prefabPath = Environment.GetEnvironmentVariable("TEXZERO_AVATAR_PREFAB");
            if (string.IsNullOrEmpty(prefabPath)) prefabPath = DefaultChocolatKaihenPrefab;

            string pngOut = Environment.GetEnvironmentVariable("TEXZERO_P19_CHOCOLAT_PNG");
            if (string.IsNullOrEmpty(pngOut)) pngOut = Path.GetFullPath("Benchmarks/chocolat_kaihen_phase19_full_gpu.png");

            string jsonOut = Environment.GetEnvironmentVariable("TEXZERO_P19_CHOCOLAT_JSON");
            if (string.IsNullOrEmpty(jsonOut)) jsonOut = Path.GetFullPath("Benchmarks/chocolat_kaihen_phase19_full_gpu.json");

            RunChocolatKaihenPhase19(prefabPath, pngOut, jsonOut);
        }

        public static void RunChocolatKaihenPhase19(string prefabAssetPath, string pngOutPath, string jsonOutPath)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabAssetPath);
            if (prefab == null)
                throw new FileNotFoundException("Chocolat_kaihen prefab not found: " + prefabAssetPath);

            GameObject keyGo = null, fillGo = null;
            try
            {
                SetupStudioLights(out keyGo, out fillGo);

                if (UnityComputeGpuAccelerator.Instance.IsAvailable)
                {
                    RgbaImage warm = ProceduralTextureFactory.CreatePlaidPattern(256);
                    List<UvSubmeshInput> wSub = BuildProceduralMultiIslandMesh(4, 2);
                    UvRepackLayout wLay = UvImportanceRepacker.ComputeLayout(wSub, warm, targetResolution: 256, padding: 6);
                    UvImportanceRepacker.ResampleRepackedImage(wLay, wSub, warm, UnityComputeGpuAccelerator.Instance);
                    AdaptiveVqBc1Encoder.Encode(warm, 128, 61440, gpuAccelerator: UnityComputeGpuAccelerator.Instance);
                    YCoCgResidualEncoder.Encode(warm, 64, 64, 64, 61440, gpuAccelerator: UnityComputeGpuAccelerator.Instance);
                }

                var specs = new (string label, string header, bool isOrig, TexZeroDataTexBudget budget, TexZeroMaxSourceResolution maxRes, TexZeroEncodingBackend backend, bool disableGpuUv)[]
                {
                    ("1. ORIGINAL (MA+AAO)", "ORIG MA+AAO", true, TexZeroDataTexBudget.Budget60KB, TexZeroMaxSourceResolution.Max1024, TexZeroEncodingBackend.Auto, false),
                    ("2. DataTex 128KB (1024) P19 Full GPU", "128K P19", false, TexZeroDataTexBudget.Budget128KB, TexZeroMaxSourceResolution.Max1024, TexZeroEncodingBackend.GpuCompute, false),
                    ("3. DataTex 256KB (2048 L3) P19 Full GPU", "256L3 P19", false, TexZeroDataTexBudget.Budget256KB, TexZeroMaxSourceResolution.Max2048, TexZeroEncodingBackend.GpuCompute, false),
                    ("4. DataTex 512KB (2048 L3) P19 Full GPU", "512L3 P19", false, TexZeroDataTexBudget.Budget512KB, TexZeroMaxSourceResolution.Max2048, TexZeroEncodingBackend.GpuCompute, false),
                    ("5. DataTex 512KB (2048 L3) P18 GPU-Enc", "512L3 P18", false, TexZeroDataTexBudget.Budget512KB, TexZeroMaxSourceResolution.Max2048, TexZeroEncodingBackend.GpuCompute, true),
                    ("6. DataTex 512KB (2048 L3) CPU", "512L3 CPU", false, TexZeroDataTexBudget.Budget512KB, TexZeroMaxSourceResolution.Max2048, TexZeroEncodingBackend.CpuDeterministic, true)
                };

                var cols = new List<ChocolatP19ColMetrics>();
                for (int i = 0; i < specs.Length; i++)
                {
                    var sp = specs[i];
                    GameObject inst = UnityEngine.Object.Instantiate(prefab);
                    inst.name = "ChocP19_" + SanitizeName(sp.header);
                    inst.transform.position = Vector3.zero;
                    inst.transform.rotation = Quaternion.identity;

                    int mipW = 0, aaoW = 0;
                    Application.LogCallback lh = (cond, st, type) =>
                    {
                        if (type != LogType.Warning && type != LogType.Error) return;
                        if (cond != null && (cond.IndexOf("MipStreaming", StringComparison.OrdinalIgnoreCase) >= 0 || cond.IndexOf("streaming mip", StringComparison.OrdinalIgnoreCase) >= 0)) mipW++;
                        if (cond != null && (cond.IndexOf("AAO", StringComparison.OrdinalIgnoreCase) >= 0 || cond.IndexOf("TraceAndOptimize", StringComparison.OrdinalIgnoreCase) >= 0)) aaoW++;
                    };

                    try
                    {
                        SetLayerRecursively(inst, 30);
                        long origVram = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(inst, out _);
                        double procMs = 0.0, coldEncMs = 0.0;
                        TexZeroBuildReport rep = null;

                        UvImportanceRepacker.DiagnosticDisableGpuUvRepack = sp.disableGpuUv;
                        Application.logMessageReceived += lh;
                        try
                        {
                            if (!sp.isOrig)
                            {
                                TexZeroEncodingCache.Clear();
                                GC.Collect();
                                GC.WaitForPendingFinalizers();
                                var opt = inst.AddComponent<TexZeroAvatarOptimizer>();
                                opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                                opt.DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
                                opt.DataTexBudget = sp.budget;
                                opt.DataTexMaxSourceResolution = sp.maxRes;
                                opt.EncodingBackend = sp.backend;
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
                            var sw = Stopwatch.StartNew();
                            AvatarProcessor.ProcessAvatar(inst);
                            sw.Stop();
                            procMs = sw.Elapsed.TotalMilliseconds;
                            if (!sp.isOrig)
                            {
                                rep = TexZeroPlugin.LastBuildReport;
                                if (rep != null)
                                    foreach (var e in rep.Entries) coldEncMs += e.EncodeTimeMs;
                            }
                        }
                        finally
                        {
                            Application.logMessageReceived -= lh;
                            UvImportanceRepacker.DiagnosticDisableGpuUvRepack = false;
                        }
                        SetLayerRecursively(inst, 30);

                        Bounds b = ComputeAvatarBounds(inst, out _, out int totalBs);
                        float h = Math.Max(0.5f, b.size.y);
                        Vector3 c = b.center;
                        float maxY = b.max.y;

                        RgbaImage fullShot = RenderCam(new Vector3(c.x, c.y, c.z + h * 1.65f), new Vector3(c.x, c.y, c.z), 30f, 384);
                        RgbaImage faceShot = RenderCam(new Vector3(c.x, maxY - h * 0.155f, c.z + h * 0.34f), new Vector3(c.x, maxY - h * 0.155f, c.z), 25f, 384);
                        RgbaImage cheekShot = RenderCam(new Vector3(c.x + h * 0.022f, maxY - h * 0.178f, c.z + h * 0.21f), new Vector3(c.x + h * 0.018f, maxY - h * 0.178f, c.z + h * 0.02f), 17f, 384);
                        RgbaImage eyeShot = RenderCam(new Vector3(c.x + h * 0.025f, maxY - h * 0.145f, c.z + h * 0.22f), new Vector3(c.x + h * 0.020f, maxY - h * 0.145f, c.z + h * 0.03f), 15f, 384);

                        long finalVram = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(inst, out _);
                        CheckAvatarShaders(inst, out int se, out int swarn);
                        MeasureUvBlockiness(inst, out _, out _, out double faceR4, out _);
                        MeasureCheekColorMean(cheekShot, out double mr, out double mg, out double mb);

                        var bd = rep?.TotalEncodeBreakdown;
                        cols.Add(new ChocolatP19ColMetrics
                        {
                            Label = sp.label,
                            ColHeader = sp.header,
                            BackendName = rep != null ? rep.EncodingBackendName : "Original",
                            UsedGpuCompute = rep != null && rep.UsedGpuCompute,
                            UsedGpuUvRepack = !sp.isOrig && !sp.disableGpuUv && rep != null && rep.UsedGpuCompute,
                            OrigVramBytes = origVram,
                            FinalVramBytes = finalVram,
                            ConvertedCount = rep != null ? rep.ConvertedMaterials : 0,
                            ShaderErrors = se,
                            ShaderWarnings = swarn,
                            MipWarnings = mipW,
                            AaoWarnings = aaoW,
                            BlendShapes = totalBs,
                            ColdEncodeMs = coldEncMs,
                            TotalProcessMs = procMs,
                            ReadMs = bd != null ? bd.TextureReadMs : 0,
                            UvRepackMs = bd != null ? bd.UvRepackMs : 0,
                            AvqMs = bd != null ? bd.AvqEncodeMs : 0,
                            YCoCgMs = bd != null ? bd.YCoCgEncodeMs : 0,
                            SecMs = bd != null ? bd.SecondaryBc5Bc1Ms : 0,
                            PackMs = bd != null ? bd.PackMs : 0,
                            FaceUvR4 = faceR4,
                            CheekMeanR = mr,
                            CheekMeanG = mg,
                            CheekMeanB = mb,
                            Shots = new[] { fullShot, faceShot, cheekShot, eyeShot }
                        });
                    }
                    finally { UnityEngine.Object.DestroyImmediate(inst); }
                }

                ChocolatP19ColMetrics origCol = cols[0];
                double origGb = origCol.CheekMeanG - origCol.CheekMeanB;
                for (int i = 1; i < cols.Count; i++)
                {
                    var cm = cols[i];
                    var q0 = ImageMetrics.Compute(origCol.Shots[0], cm.Shots[0]);
                    var q1 = ImageMetrics.Compute(origCol.Shots[1], cm.Shots[1]);
                    var q2 = ImageMetrics.Compute(origCol.Shots[2], cm.Shots[2]);
                    var q3 = ImageMetrics.Compute(origCol.Shots[3], cm.Shots[3]);
                    cm.FullPsnrDb = q0.PsnrRgbDb; cm.FullSsim = q0.Ssim;
                    cm.FacePsnrDb = q1.PsnrRgbDb; cm.FaceSsim = q1.Ssim;
                    cm.CheekPsnrDb = q2.PsnrRgbDb; cm.CheekSsim = q2.Ssim;
                    cm.EyePsnrDb = q3.PsnrRgbDb; cm.EyeSsim = q3.Ssim;
                    cm.CheekWarmthDeltaGb = (cm.CheekMeanG - cm.CheekMeanB) - origGb;
                    Debug.Log($"[Phase 19 Chocolat | {cm.Label}] VRAM={VramEstimator.BytesToMegabytes(cm.FinalVramBytes):F2}MB | Enc={cm.ColdEncodeMs:F0}ms Tot={cm.TotalProcessMs:F0}ms (Read={cm.ReadMs:F0} UV={cm.UvRepackMs:F0} AVQ={cm.AvqMs:F0} YCoCg={cm.YCoCgMs:F0} Sec={cm.SecMs:F0}) | Face={cm.FacePsnrDb:F2}dB | Cheek={cm.CheekPsnrDb:F2}dB dGB={cm.CheekWarmthDeltaGb:+0.0000;-0.0000} | Eye={cm.EyePsnrDb:F2}dB | R4={cm.FaceUvR4:F3} | E={cm.ShaderErrors} W={cm.ShaderWarnings} Mip={cm.MipWarnings} AAO={cm.AaoWarnings} BS={cm.BlendShapes}");
                }

                string[] rLabels = { "FULL BODY", "FACE CLOSEUP", "CHEEK ZOOM", "EYE ZOOM" };
                string[] cHeaders = new string[cols.Count];
                var cells = new RgbaImage[4, cols.Count];
                var subs = new string[4, cols.Count];
                for (int c = 0; c < cols.Count; c++)
                {
                    var m = cols[c];
                    cHeaders[c] = m.ColHeader;
                    for (int r = 0; r < 4; r++) cells[r, c] = m.Shots[r];
                    double mb = VramEstimator.BytesToMegabytes(m.FinalVramBytes);
                    if (c == 0)
                    {
                        subs[0, c] = $"{mb:F2}MB REF";
                        subs[1, c] = $"R4:{m.FaceUvR4:F3}";
                        subs[2, c] = $"RGB:{m.CheekMeanR:F2}/{m.CheekMeanG:F2}/{m.CheekMeanB:F2}";
                        subs[3, c] = $"BS:{m.BlendShapes}";
                    }
                    else
                    {
                        subs[0, c] = $"{mb:F2}MB {m.ColdEncodeMs / 1000.0:F2}S";
                        subs[1, c] = $"FC:{m.FacePsnrDb:F1}DB UV:{m.UvRepackMs:F0}MS";
                        subs[2, c] = $"CHK:{m.CheekPsnrDb:F1}DB dGB:{m.CheekWarmthDeltaGb:+0.000;-0.000}";
                        subs[3, c] = $"EYE:{m.EyePsnrDb:F1}DB R4:{m.FaceUvR4:F3}";
                    }
                }

                string pngDir = Path.GetDirectoryName(pngOutPath);
                if (!string.IsNullOrEmpty(pngDir)) Directory.CreateDirectory(pngDir);
                RgbaImage sheet = SimplePngWriter.BuildComparisonGrid(rLabels, cHeaders, cells, subs, cellSize: 384);
                SimplePngWriter.SavePng(pngOutPath, sheet);
                Debug.Log("[Phase 19 Chocolat] Saved PNG: " + pngOutPath);

                var payload = new ChocolatP19Payload
                {
                    UnityVersion = Application.unityVersion,
                    GpuName = SystemInfo.graphicsDeviceName,
                    PrefabPath = prefabAssetPath,
                    Columns = cols
                };
                string jsonDir = Path.GetDirectoryName(jsonOutPath);
                if (!string.IsNullOrEmpty(jsonDir)) Directory.CreateDirectory(jsonDir);
                File.WriteAllText(jsonOutPath, JsonUtility.ToJson(payload, true), new UTF8Encoding(false));
                Debug.Log("[Phase 19 Chocolat] Saved JSON: " + jsonOutPath);
            }
            finally
            {
                UvImportanceRepacker.DiagnosticDisableGpuUvRepack = false;
                if (keyGo != null) UnityEngine.Object.DestroyImmediate(keyGo);
                if (fillGo != null) UnityEngine.Object.DestroyImmediate(fillGo);
            }
        }

        // =========================================================================================
        // Helpers
        // =========================================================================================
        private static ManukaP19ColMetrics CaptureManukaColumn(
            GameObject prefab,
            string label,
            string colHeader,
            string tierTag,
            string condTag,
            bool disableGpuUv,
            Action<TexZeroAvatarOptimizer> configure,
            bool checkBitExactRepeat)
        {
            GameObject instance = UnityEngine.Object.Instantiate(prefab);
            instance.name = "MANUKA_P19_" + SanitizeName(colHeader);
            instance.transform.position = Vector3.zero;
            instance.transform.rotation = Quaternion.identity;

            try
            {
                SetLayerRecursively(instance, 30);
                double coldEncodeMs = 0.0;
                double totalProcessMs = 0.0;
                TexZeroBuildReport report = null;
                var matNotes = new List<string>();
                bool bitExactRepeat = false;

                if (configure != null)
                {
                    UvImportanceRepacker.DiagnosticDisableGpuUvRepack = disableGpuUv;
                    try
                    {
                        TexZeroEncodingCache.Clear();
                        GC.Collect();
                        GC.WaitForPendingFinalizers();

                        var opt = instance.AddComponent<TexZeroAvatarOptimizer>();
                        configure(opt);

                        var swP = Stopwatch.StartNew();
                        AvatarProcessor.ProcessAvatar(instance);
                        swP.Stop();
                        totalProcessMs = swP.Elapsed.TotalMilliseconds;
                        report = TexZeroPlugin.LastBuildReport;
                        if (report != null)
                        {
                            foreach (var e in report.Entries)
                            {
                                coldEncodeMs += e.EncodeTimeMs;
                                matNotes.Add($"`{e.MaterialName}` -> **{e.AppliedMode}** ({VramEstimator.BytesToMegabytes(e.OriginalTextureBytes):F2} -> {VramEstimator.BytesToMegabytes(e.FinalTextureBytes):F2} MB, {e.EncodeTimeMs:F0} ms, UV={e.EncodeBreakdown?.UvRepackMs:F0}ms): {e.Note}");
                            }
                        }
                        if (coldEncodeMs < 0.1) coldEncodeMs = totalProcessMs;

                        if (checkBitExactRepeat)
                        {
                            List<byte[]> snap1 = SnapshotAvatarDataTextures(instance);
                            GameObject inst2 = UnityEngine.Object.Instantiate(prefab);
                            try
                            {
                                TexZeroEncodingCache.Clear();
                                var opt2 = inst2.AddComponent<TexZeroAvatarOptimizer>();
                                configure(opt2);
                                AvatarProcessor.ProcessAvatar(inst2);
                                List<byte[]> snap2 = SnapshotAvatarDataTextures(inst2);
                                bitExactRepeat = (snap1.Count == snap2.Count && snap1.Count > 0);
                                for (int k = 0; bitExactRepeat && k < snap1.Count; k++)
                                {
                                    if (snap1[k].Length != snap2[k].Length) { bitExactRepeat = false; break; }
                                    for (int bi = 0; bi < snap1[k].Length; bi++)
                                        if (snap1[k][bi] != snap2[k][bi]) { bitExactRepeat = false; break; }
                                }
                                Debug.Log($"[Phase 19 MANUKA Bit-Determinism | {colHeader}] {snap1.Count} DataTextures compared -> {(bitExactRepeat ? "100% BIT-EXACT" : "MISMATCH!")}");
                            }
                            finally { UnityEngine.Object.DestroyImmediate(inst2); }
                        }
                    }
                    finally
                    {
                        UvImportanceRepacker.DiagnosticDisableGpuUvRepack = false;
                    }
                    SetLayerRecursively(instance, 30);
                }

                Bounds bounds = ComputeAvatarBounds(instance, out int activeTris, out int totalBs);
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

                var bd = report?.TotalEncodeBreakdown;
                Debug.Log($"[Phase 19 MANUKA | {colHeader}] Tier={tierTag} | VRAM={VramEstimator.BytesToMegabytes(uniqueGpuBytes):F2}MB | GPU={gpuMs:F3}ms | ColdEnc={coldEncodeMs:F0}ms (TotProc={totalProcessMs:F0}ms) | Breakdown: {(bd != null ? bd.BuildCompactSummary() : "-")} | err={errs}/warn={warns}");

                return new ManukaP19ColMetrics
                {
                    Label = label,
                    ColHeader = colHeader,
                    TierTag = tierTag,
                    ConditionTag = condTag,
                    BackendName = report != null ? report.EncodingBackendName : "Original",
                    UsedGpuCompute = report != null && report.UsedGpuCompute,
                    UsedGpuUvRepack = !disableGpuUv && report != null && report.UsedGpuCompute,
                    UniqueGpuVramBytes = uniqueGpuBytes,
                    ProfilerRuntimeTexBytes = profBytes,
                    UniqueTextureCount = uniqueTexCount,
                    ActiveTriangles = activeTris,
                    TotalBlendShapes = totalBs,
                    ShaderErrors = errs,
                    ShaderWarnings = warns,
                    AvgGpuFrameMs = gpuMs,
                    ColdEncodeMs = coldEncodeMs,
                    TotalProcessMs = totalProcessMs,
                    ReadMs = bd != null ? bd.TextureReadMs : 0,
                    UvRepackMs = bd != null ? bd.UvRepackMs : 0,
                    AvqMs = bd != null ? bd.AvqEncodeMs : 0,
                    YCoCgMs = bd != null ? bd.YCoCgEncodeMs : 0,
                    SecMs = bd != null ? bd.SecondaryBc5Bc1Ms : 0,
                    PackMs = bd != null ? bd.PackMs : 0,
                    UvHairR4 = uvHairR4,
                    UvHairR8 = uvHairR8,
                    UvFaceR4 = uvFaceR4,
                    UvFaceR8 = uvFaceR8,
                    BitExactRepeatCheck = bitExactRepeat,
                    MaterialNotes = matNotes,
                    Shots = new[] { fullShot, upperShot, faceShot, eyeShot, sleeveShot }
                };
            }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
        }

        private static List<byte[]> SnapshotAvatarDataTextures(GameObject root)
        {
            var list = new List<byte[]>();
            var seen = new HashSet<Material>();
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null || !seen.Add(m)) continue;
                    if (m.HasProperty("_TZ_DataTex") && m.GetTexture("_TZ_DataTex") is Texture2D dt)
                        list.Add(dt.GetRawTextureData());
                }
            }
            return list;
        }

        private static List<UvSubmeshInput> BuildProceduralMultiIslandMesh(int targetIslands, int subdivPerIsland)
        {
            int grid = Math.Max(2, (int)Math.Ceiling(Math.Sqrt(targetIslands)));
            var uvs = new List<Float2>();
            var tris = new List<int>();
            float cell = 1f / grid;
            float margin = cell * 0.12f;

            for (int gy = 0; gy < grid; gy++)
            {
                for (int gx = 0; gx < grid; gx++)
                {
                    float u0 = gx * cell + margin;
                    float v0 = gy * cell + margin;
                    float u1 = (gx + 1) * cell - margin;
                    float v1 = (gy + 1) * cell - margin;
                    int baseV = uvs.Count;
                    int n = Math.Max(1, subdivPerIsland);
                    for (int iy = 0; iy <= n; iy++)
                    {
                        float ty = (float)iy / n;
                        for (int ix = 0; ix <= n; ix++)
                        {
                            float tx = (float)ix / n;
                            uvs.Add(new Float2(u0 + (u1 - u0) * tx, v0 + (v1 - v0) * ty));
                        }
                    }
                    int stride = n + 1;
                    for (int iy = 0; iy < n; iy++)
                    {
                        for (int ix = 0; ix < n; ix++)
                        {
                            int a = baseV + iy * stride + ix;
                            int b = a + 1;
                            int c = a + stride;
                            int d = c + 1;
                            tris.Add(a); tris.Add(b); tris.Add(d);
                            tris.Add(a); tris.Add(d); tris.Add(c);
                        }
                    }
                }
            }

            return new List<UvSubmeshInput>
            {
                new UvSubmeshInput { MeshIndex = 0, SubmeshIndex = 0, Uv0 = uvs, Triangles = tris.ToArray() }
            };
        }

        private static RgbaImage MakeBrightHighContrastPattern(int res)
        {
            RgbaImage img = ProceduralTextureFactory.CreateSharpLogoAndStripes(res);
            LiftBlackFloor(img, 0.18f, 0.96f);
            return img;
        }

        private static RgbaImage MakeBrightAnimePattern(int res)
        {
            RgbaImage img = ProceduralTextureFactory.CreateAnimeCostumePattern(res);
            LiftBlackFloor(img, 0.18f, 0.96f);
            return img;
        }

        private static RgbaImage MakeBrightPlaidPattern(int res)
        {
            RgbaImage img = ProceduralTextureFactory.CreatePlaidPattern(res);
            LiftBlackFloor(img, 0.18f, 0.96f);
            return img;
        }

        private static RgbaImage MakeBrightHairPattern(int res)
        {
            RgbaImage img = ProceduralTextureFactory.CreateHairStrandsPattern(res);
            LiftBlackFloor(img, 0.18f, 0.96f);
            return img;
        }

        private static void LiftBlackFloor(RgbaImage img, float lo, float hi)
        {
            float[] p = img.Pixels;
            for (int i = 0; i < p.Length; i += 4)
            {
                p[i] = lo + (hi - lo) * p[i];
                p[i + 1] = lo + (hi - lo) * p[i + 1];
                p[i + 2] = lo + (hi - lo) * p[i + 2];
                p[i + 3] = 1f;
            }
        }

        private static RgbaImage MakeSyntheticNormal512()
        {
            var img = new RgbaImage(512, 512);
            for (int y = 0; y < 512; y++)
            {
                for (int x = 0; x < 512; x++)
                {
                    float nx = 0.5f + 0.35f * (float)Math.Sin(x * 0.08 + y * 0.03);
                    float ny = 0.5f + 0.35f * (float)Math.Cos(y * 0.08 - x * 0.02);
                    img.SetPixel(x, y, new Float4(nx, ny, 1f, 1f));
                }
            }
            return img;
        }

        private static int CountDarkSeamOutliers(RgbaImage atlas, UvRepackLayout layout)
        {
            int count = 0;
            int res = atlas.Width;
            for (int i = 0; i < layout.Islands.Count; i++)
            {
                UvRepackedIsland isl = layout.Islands[i];
                int x0 = Math.Max(0, isl.DstX - 4);
                int y0 = Math.Max(0, isl.DstY - 4);
                int x1 = Math.Min(res - 1, isl.DstX + isl.DstW + 3);
                int y1 = Math.Min(res - 1, isl.DstY + isl.DstH + 3);
                for (int py = y0; py <= y1; py++)
                {
                    for (int px = x0; px <= x1; px++)
                    {
                        Float4 c = atlas.GetPixel(px, py);
                        if (c.X < 0.08f && c.Y < 0.08f && c.Z < 0.08f) count++;
                    }
                }
            }
            return count;
        }

        private static RgbaImage BuildAmplifiedDiff(RgbaImage a, RgbaImage b, float gain)
        {
            int w = a.Width, h = a.Height;
            var diff = new RgbaImage(w, h);
            float[] pa = a.Pixels, pb = b.Pixels, pd = diff.Pixels;
            for (int i = 0; i < pa.Length; i += 4)
            {
                pd[i] = Math.Min(1f, Math.Abs(pa[i] - pb[i]) * gain);
                pd[i + 1] = Math.Min(1f, Math.Abs(pa[i + 1] - pb[i + 1]) * gain);
                pd[i + 2] = Math.Min(1f, Math.Abs(pa[i + 2] - pb[i + 2]) * gain);
                pd[i + 3] = 1f;
            }
            return diff;
        }

        private static RgbaImage CropRegion(RgbaImage src, int x0, int y0, int w, int h)
        {
            var dst = new RgbaImage(w, h);
            for (int y = 0; y < h; y++)
            {
                int sy = Math.Max(0, Math.Min(src.Height - 1, y0 + y));
                for (int x = 0; x < w; x++)
                {
                    int sx = Math.Max(0, Math.Min(src.Width - 1, x0 + x));
                    dst.SetPixel(x, y, src.GetPixel(sx, sy));
                }
            }
            return dst;
        }

        private static void ComputeManukaQualityAgainst(ManukaP19ColMetrics orig, ManukaP19ColMetrics target)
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
            if (count > 0) { gradErr = errSum / count; smoothRatio = refSum > 1e-8 ? (candSum / refSum) : 1.0; }
        }

        private static void MeasureCheekColorMean(RgbaImage cheekShot, out double mr, out double mg, out double mb)
        {
            mr = 0; mg = 0; mb = 0;
            if (cheekShot == null) return;
            int w = cheekShot.Width, h = cheekShot.Height;
            int x0 = w / 4, x1 = (w * 3) / 4, y0 = h / 4, y1 = (h * 3) / 4;
            long cnt = 0;
            for (int y = y0; y < y1; y++)
            {
                for (int x = x0; x < x1; x++)
                {
                    Float4 px = cheekShot.GetPixel(x, y);
                    if (px.X > 0.78f && px.Y > 0.65f && px.Z > 0.65f)
                    {
                        mr += px.X; mg += px.Y; mb += px.Z; cnt++;
                    }
                }
            }
            if (cnt > 0) { mr /= cnt; mg /= cnt; mb /= cnt; }
        }

        private static void MeasureUvBlockiness(GameObject root, out double hairR4, out double hairR8, out double faceR4, out double faceR8)
        {
            hairR4 = 0; hairR8 = 0; faceR4 = 0; faceR8 = 0;
            Mesh quad = CreateQuadMesh(4, "P19UvBlkQuad");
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

        private static double MeasureAvatarGpuFrameMs(Vector3 camPos, Vector3 lookAt, float fov, int size, int warmup, int samples)
        {
            var camGo = new GameObject("P19AvPerfCam");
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
            var camGo = new GameObject("P19RenderCam");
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
            keyGo = new GameObject("P19KeyLight");
            var key = keyGo.AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.15f;
            key.color = new Color(1.0f, 0.98f, 0.96f);
            keyGo.transform.rotation = Quaternion.Euler(28f, 155f, 0f);

            fillGo = new GameObject("P19FillLight");
            var fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.45f;
            fill.color = new Color(0.88f, 0.92f, 1.0f);
            fillGo.transform.rotation = Quaternion.Euler(12f, -145f, 0f);

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.48f);
        }

        private static Bounds ComputeAvatarBounds(GameObject root, out int activeTris, out int totalBlendShapes)
        {
            activeTris = 0; totalBlendShapes = 0;
            bool hasBounds = false;
            var bounds = new Bounds(Vector3.zero, Vector3.one);
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || !r.gameObject.activeInHierarchy || !r.enabled) continue;
                if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null)
                {
                    smr.updateWhenOffscreen = true;
                    activeTris += smr.sharedMesh.triangles.Length / 3;
                    totalBlendShapes += smr.sharedMesh.blendShapeCount;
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
                        foreach (ShaderMessage msg in ShaderUtil.GetShaderMessages(m.shader))
                        {
                            if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error) errs++;
                            else if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Warning) warns++;
                        }
                    }
                }
            }
        }

        private static void SetLayerRecursively(GameObject go, int layer)
        {
            if (go == null) return;
            go.layer = layer;
            foreach (Transform ch in go.transform) SetLayerRecursively(ch.gameObject, layer);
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
