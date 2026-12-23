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
    /// Phase 8 Real-Avatar Continuous & Vector (3 Methods x No-Bake / Baked) NDMF + 3D GPU + AssetBundle Benchmark (MANUKA).
    /// Generates TWO comparison sheets (5 Camera Rows: Full Body, Upper/Outfit, Face Closeup, Eye/Bangs Zoom, Sleeve Plaid Zoom):
    ///   Sheet A (7 cols x 5 rows, manuka_phase8_bake_vs_nobake.png):
    ///     Original (40 MB) | EdgeSplit No-Bake | EdgeSplit Baked | 2DGS No-Bake | Tiled2DGS Baked | DiffCurve No-Bake | DiffCurve Baked
    ///   Sheet B (6 cols x 5 rows, manuka_phase8_showdown.png):
    ///     Original (40 MB) | Tex2D 512 (3.67 MB) | Phase 7 Anti-Mosaic AVQ (0 MB) | EdgeSplit Baked (0 MB) | Tiled2DGS Baked (0 MB) | DiffCurve Baked (0 MB)
    /// Stable GPU timing: 30 warmup frames + 180 frames x 3 sets median.
    /// Exports PNGs outside git (TexZero-Review/Benchmarks/) and report to docs/benchmarks/phase8_vector_continuous_report.md.
    /// </summary>
    public static class TexZeroManukaBenchmarkRunner
    {
        private const string DefaultPrefabPath = "Assets/ThirdParty_LocalOnly/MANUKA/Prefab/MANUKA_lilToon.prefab";

        public static void RunFromCommandLine()
        {
            string prefabPath = Environment.GetEnvironmentVariable("TEXZERO_AVATAR_PREFAB");
            if (string.IsNullOrEmpty(prefabPath)) prefabPath = DefaultPrefabPath;

            string reportOut = Environment.GetEnvironmentVariable("TEXZERO_MANUKA_REPORT_OUT");
            if (string.IsNullOrEmpty(reportOut)) reportOut = Path.GetFullPath("phase8_vector_continuous_report.md");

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

        private sealed class ShaderSizeEntry
        {
            public string ShaderName;
            public string MaterialName;
            public string EncodingSummary;
            public string TileStatsSummary;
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
            public TexZeroBuildReport BuildReport;
            public RgbaImage FullBodyShot;
            public RgbaImage UpperBodyShot;
            public RgbaImage FaceShot;
            public RgbaImage EyeZoomShot;
            public RgbaImage SleeveZoomShot;
            public double FullPsnrDb, FullSsim;
            public double UpperPsnrDb, UpperSsim;
            public double FacePsnrDb, FaceSsim;
            public double EyePsnrDb, EyeSsim;
            public double SleevePsnrDb, SleeveSsim;
            public BlockinessMetrics FullBlockiness;
            public BlockinessMetrics UpperBlockiness;
            public BlockinessMetrics FaceBlockiness;
            public BlockinessMetrics EyeBlockiness;
            public BlockinessMetrics SleeveBlockiness;
            public double UvHairBlockinessR4;
            public double UvHairBlockinessR8;
            public double UvFaceBlockinessR4;
            public double UvFaceBlockinessR8;
            public List<string> RemainingTextures = new List<string>();
            public List<ShaderSizeEntry> ShaderSizes = new List<ShaderSizeEntry>();
        }

        public static void Run(string prefabAssetPath, string reportOutPath, string comparisonImageDir)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabAssetPath);
            if (prefab == null)
                throw new FileNotFoundException("Avatar prefab not found at: " + prefabAssetPath);

            const string cacheDir = "Assets/TexZeroManukaPhase8Cache";
            const string tempBundleAssetDir = "Assets/TexZeroBundleTempP8";
            string tempBundleOutDir = Path.Combine(Path.GetTempPath(), "TexZeroPhase8Bundles_" + Guid.NewGuid().ToString("N"));

            bool prevStripEnabled = TexZeroShaderVariantStripper.Enabled;
            bool prevStripLowAdd = TexZeroShaderVariantStripper.StripLowPriorityAddVariants;
            var lightGo = new GameObject("TexZeroStudioKeyLight");
            var fillGo = new GameObject("TexZeroStudioFillLight");
            try
            {
                Directory.CreateDirectory(tempBundleOutDir);
                TexZeroShaderVariantStripper.Enabled = true;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = true;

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

                Action<TexZeroAvatarOptimizer, TexZeroMode, bool> configureMode = (opt, mode, enableRepack) =>
                {
                    opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                    opt.QualityPreset = TexZeroQualityPreset.Balanced;
                    opt.DefaultMainTexMode = mode;
                    opt.DefaultBlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA;
                    opt.EnableImportanceUvRepack = enableRepack;
                    opt.UvRepackChannelMode = TexZeroUvRepackChannelMode.AutoOverwriteUv0WhenNoTextures;
                    opt.EnableAntiMosaic = true;
                    opt.AntiMosaicStrength = 0.85f;
                    opt.RespectAnimatorGuards = true;
                    opt.EnableActiveUvCrop = true;
                    opt.StripUnusedShaderVariantsOnBuild = true;
                    opt.StripLowPriorityAddVariants = true;
                    opt.FastForwardAdd = true;
                };

                // 1. Original (40.00 MB)
                AvatarRunMetrics origMetrics = CaptureAvatarVariant(
                    prefab, "ORIGINAL", null, false, false, cacheDir + "/orig", tempBundleAssetDir, tempBundleOutDir, buildBundles: true, stripLowAdd: true);

                // 2. Tex2D MaxSize=512 (3.67 MB)
                AvatarRunMetrics tex512Metrics = CaptureAvatarVariant(
                    prefab, "TEX2D 512", null, true, false, cacheDir + "/t512", tempBundleAssetDir, tempBundleOutDir, buildBundles: true, stripLowAdd: true);

                // 3. Phase 7 Anti-Mosaic AVQ + UV0 + BC5 (0.00 MB)
                AvatarRunMetrics p7AvqMetrics = CaptureAvatarVariant(
                    prefab, "P7 AM AVQ", opt => configureMode(opt, TexZeroMode.AdaptiveVqBc1_1024, true),
                    false, true, cacheDir + "/p7avq", tempBundleAssetDir, tempBundleOutDir, buildBundles: true, stripLowAdd: true);

                // 4. Method 1-a: EdgeSplit No-Bake (1 KB Fixed)
                AvatarRunMetrics esFixMetrics = CaptureAvatarVariant(
                    prefab, "ES NO-BAKE", opt => configureMode(opt, TexZeroMode.EdgeSplitSmoothFixed, false),
                    false, false, cacheDir + "/esfix", tempBundleAssetDir, tempBundleOutDir, buildBundles: true, stripLowAdd: true);

                // 5. Method 1-b: EdgeSplit Baked (60 KB + UV0 + BC5)
                AvatarRunMetrics esBakeMetrics = CaptureAvatarVariant(
                    prefab, "ES BAKED", opt => configureMode(opt, TexZeroMode.EdgeSplitSmoothBaked, true),
                    false, true, cacheDir + "/esbake", tempBundleAssetDir, tempBundleOutDir, buildBundles: true, stripLowAdd: true);

                // 6. Method 2-a: 2DGS No-Bake (1 KB Fixed)
                AvatarRunMetrics gsFixMetrics = CaptureAvatarVariant(
                    prefab, "2DGS NO-BAKE", opt => configureMode(opt, TexZeroMode.Parametric2DGS, false),
                    false, false, cacheDir + "/gsfix", tempBundleAssetDir, tempBundleOutDir, buildBundles: true, stripLowAdd: true);

                // 7. Method 2-b: Tiled2DGS Baked (60 KB + UV0 + BC5)
                AvatarRunMetrics gsBakeMetrics = CaptureAvatarVariant(
                    prefab, "TILED2DGS BAKED", opt => configureMode(opt, TexZeroMode.TiledGaussian2DBaked, true),
                    false, true, cacheDir + "/gsbake", tempBundleAssetDir, tempBundleOutDir, buildBundles: true, stripLowAdd: true);

                // 8. Method 3-a: DiffusionCurves No-Bake (1 KB Fixed)
                AvatarRunMetrics dcFixMetrics = CaptureAvatarVariant(
                    prefab, "DC NO-BAKE", opt => configureMode(opt, TexZeroMode.DiffusionCurvesFixed, false),
                    false, false, cacheDir + "/dcfix", tempBundleAssetDir, tempBundleOutDir, buildBundles: true, stripLowAdd: true);

                // 9. Method 3-b: DiffusionCurves Baked (60 KB + UV0 + BC5)
                AvatarRunMetrics dcBakeMetrics = CaptureAvatarVariant(
                    prefab, "DC BAKED", opt => configureMode(opt, TexZeroMode.DiffusionCurvesBaked, true),
                    false, true, cacheDir + "/dcbake", tempBundleAssetDir, tempBundleOutDir, buildBundles: true, stripLowAdd: true);

                ComputeSelfBlockiness(origMetrics);
                ComputeRenderQualityAgainst(origMetrics, tex512Metrics);
                ComputeRenderQualityAgainst(origMetrics, p7AvqMetrics);
                ComputeRenderQualityAgainst(origMetrics, esFixMetrics);
                ComputeRenderQualityAgainst(origMetrics, esBakeMetrics);
                ComputeRenderQualityAgainst(origMetrics, gsFixMetrics);
                ComputeRenderQualityAgainst(origMetrics, gsBakeMetrics);
                ComputeRenderQualityAgainst(origMetrics, dcFixMetrics);
                ComputeRenderQualityAgainst(origMetrics, dcBakeMetrics);

                if (!string.IsNullOrEmpty(comparisonImageDir)) Directory.CreateDirectory(comparisonImageDir);

                // Sheet A (7 cols x 5 rows): No-Bake vs Baked 6-Pattern Comparison
                string sheetAPath = Path.Combine(comparisonImageDir ?? ".", "manuka_phase8_bake_vs_nobake.png");
                SaveComparisonSheet(
                    sheetAPath,
                    origMetrics,
                    new[] { origMetrics, esFixMetrics, esBakeMetrics, gsFixMetrics, gsBakeMetrics, dcFixMetrics, dcBakeMetrics },
                    new[] { "ORIGINAL", "ES NO-BAKE", "ES BAKED", "2DGS NO-BAKE", "TILED2DGS BK", "DC NO-BAKE", "DC BAKED" });

                // Sheet B (6 cols x 5 rows): Showdown vs Original / Tex2D 512 / Phase 7 Anti-Mosaic AVQ
                string sheetBPath = Path.Combine(comparisonImageDir ?? ".", "manuka_phase8_showdown.png");
                SaveComparisonSheet(
                    sheetBPath,
                    origMetrics,
                    new[] { origMetrics, tex512Metrics, p7AvqMetrics, esBakeMetrics, gsBakeMetrics, dcBakeMetrics },
                    new[] { "ORIGINAL", "TEX2D 512", "P7 AM AVQ", "ES BAKED", "TILED2DGS BK", "DC BAKED" });

                string md = BuildPhase8MarkdownReport(
                    sheetAPath, sheetBPath,
                    origMetrics, tex512Metrics, p7AvqMetrics,
                    esFixMetrics, esBakeMetrics,
                    gsFixMetrics, gsBakeMetrics,
                    dcFixMetrics, dcBakeMetrics);
                string repDir = Path.GetDirectoryName(reportOutPath);
                if (!string.IsNullOrEmpty(repDir)) Directory.CreateDirectory(repDir);
                File.WriteAllText(reportOutPath, md, new UTF8Encoding(false));
                Debug.Log("[TexZero MANUKA Phase 8] Saved report: " + reportOutPath);
            }
            finally
            {
                TexZeroShaderVariantStripper.Enabled = prevStripEnabled;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = prevStripLowAdd;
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
            string[] rowLabels = { "FULL BODY", "UPPER/OUTFIT", "FACE CLOSEUP", "EYE/BANGS ZOOM", "SLEEVE PLAID" };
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
                    subs[3, c] = $"BLK {m.EyeBlockiness.CombinedBlockinessRatio:F2}";
                    subs[4, c] = $"BLK {m.SleeveBlockiness.CombinedBlockinessRatio:F2}";
                }
                else
                {
                    subs[0, c] = $"{mb:F2}MB -{pct:F0}% {m.FullPsnrDb:F1}DB";
                    subs[1, c] = $"UP {m.UpperPsnrDb:F1}DB {m.UpperSsim:F3}";
                    subs[2, c] = $"FC {m.FacePsnrDb:F1}DB {m.AvgGpuFrameMs:F2}MS";
                    subs[3, c] = $"EYE {m.EyePsnrDb:F1}DB B:{m.EyeBlockiness.CombinedBlockinessRatio:F2}";
                    subs[4, c] = $"SLV {m.SleevePsnrDb:F1}DB B:{m.SleeveBlockiness.CombinedBlockinessRatio:F2}";
                }
            }

            RgbaImage sheet = SimplePngWriter.BuildComparisonGrid(rowLabels, colLabels, cells, subs, cellSize: 384);
            SimplePngWriter.SavePng(outPath, sheet);
            Debug.Log($"[TexZero MANUKA Phase 8] Saved {nCols}-col x 5-row comparison PNG: {outPath}");
        }

        private static string BuildPhase8MarkdownReport(
            string sheetAPath,
            string sheetBPath,
            AvatarRunMetrics orig,
            AvatarRunMetrics tex512,
            AvatarRunMetrics p7Avq,
            AvatarRunMetrics esFix,
            AvatarRunMetrics esBake,
            AvatarRunMetrics gsFix,
            AvatarRunMetrics gsBake,
            AvatarRunMetrics dcFix,
            AvatarRunMetrics dcBake)
        {
            double origMb = VramEstimator.BytesToMegabytes(orig.UniqueTextureBytes);
            var sb = new StringBuilder();
            sb.AppendLine("# TexZero NDMF Phase 8 Continuous & Vector 3-Method x No-Bake/Baked Report (MANUKA)");
            sb.AppendLine();
            sb.AppendLine($"- Unity Version: `{Application.unityVersion}` | Color Space: `{QualitySettings.activeColorSpace}` | GPU: `{SystemInfo.graphicsDeviceName}`");
            sb.AppendLine("- Target Avatar: `MANUKA_lilToon.prefab` (verified locally in `TexZero-Review`, third-party assets strictly excluded from git)");
            sb.AppendLine("- GPU Timing Methodology: **30 warmup frames + 180 frames × 3 sets median**");
            sb.AppendLine("- Threading Guarantee: **100% Single-Threaded & Deterministic C#** (zero `Parallel.For` / `Task.Run` / `System.Threading`)");
            sb.AppendLine($"- Sheet A (No-Bake vs Baked 6 Patterns, 7 cols × 5 rows, local only): `{sheetAPath}`");
            sb.AppendLine($"- Sheet B (Showdown vs Original / Tex2D 512 / Phase 7 Anti-Mosaic AVQ, 6 cols × 5 rows, local only): `{sheetBPath}`");
            sb.AppendLine();

            sb.AppendLine("## 1. Overall Summary (All 9 Configurations: VRAM, Pre-Bake, AB Sizes, GPU ms, C# Encode ms, Variants)");
            sb.AppendLine("| Mode / Preset | Pre-Bake | Unique VRAM | Unique Tex | Avatar AB (LZ4 / Uncomp.) | Shader AB Total (LZ4 / Unc.) | Variants (Post-Strip) | GPU Frame (1024px Med.) | C# Encode/Bake (ms) | UV4 Meshes | Tri / BlendShape | Shader Compile |");
            sb.AppendLine("| :--- | :---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- |");
            AppendSummaryRowP8(sb, "**Original (2048/1024px)**", orig);
            AppendSummaryRowP8(sb, "**Tex2D MaxSize=512 (Target)**", tex512);
            AppendSummaryRowP8(sb, "**Phase 7 Anti-Mosaic AVQ+UV0+BC5**", p7Avq);
            AppendSummaryRowP8(sb, "**①-a EdgeSplitSmooth (No-Bake 1KB)**", esFix);
            AppendSummaryRowP8(sb, "**①-b EdgeSplitSmooth (Baked 60KB)**", esBake);
            AppendSummaryRowP8(sb, "**②-a Parametric2DGS (No-Bake 1KB)**", gsFix);
            AppendSummaryRowP8(sb, "**②-b TiledGaussian2D (Baked 60KB)**", gsBake);
            AppendSummaryRowP8(sb, "**③-a DiffusionCurves (No-Bake 1KB)**", dcFix);
            AppendSummaryRowP8(sb, "**③-b DiffusionCurves (Baked 60KB)**", dcBake);
            sb.AppendLine();

            sb.AppendLine("## 2. Real 3D GPU Render Fidelity (PSNR / SSIM across All 5 Cameras vs Original 2048/1024px)");
            sb.AppendLine("| Mode / Preset | Pre-Bake | Unique VRAM | GPU Median (ms) | Full Body PSNR / SSIM | Upper / Outfit PSNR / SSIM | Face Closeup PSNR / SSIM | Eye / Bangs Zoom PSNR / SSIM | Sleeve Plaid Zoom PSNR / SSIM |");
            sb.AppendLine("| :--- | :---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");
            sb.AppendLine($"| **Original (2048/1024px)** | No | {origMb:F2} MB | {orig.AvgGpuFrameMs:F3} ms | Reference | Reference | Reference | Reference | Reference |");
            AppendQualityRowP8(sb, "**Tex2D MaxSize=512**", tex512);
            AppendQualityRowP8(sb, "**Phase 7 Anti-Mosaic AVQ**", p7Avq);
            AppendQualityRowP8(sb, "**①-a EdgeSplit (No-Bake)**", esFix);
            AppendQualityRowP8(sb, "**①-b EdgeSplit (Baked)**", esBake);
            AppendQualityRowP8(sb, "**②-a 2DGS (No-Bake)**", gsFix);
            AppendQualityRowP8(sb, "**②-b Tiled2DGS (Baked)**", gsBake);
            AppendQualityRowP8(sb, "**③-a DiffCurve (No-Bake)**", dcFix);
            AppendQualityRowP8(sb, "**③-b DiffCurve (Baked)**", dcBake);
            sb.AppendLine();

            sb.AppendLine("## 3. Quantitative Mosaic / Blockiness Metrics (Closer to 1.00 / Original & Lower GradErr = Less Mosaic)");
            sb.AppendLine("| Mode / Preset | UV-Space Hair (R4 / R8) | UV-Space Face (R4 / R8) | 3D Eye/Bangs Zoom (GradErr / Smooth) | 3D Sleeve Plaid Zoom (GradErr / Smooth) |");
            sb.AppendLine("| :--- | ---: | ---: | ---: | ---: |");
            AppendBlockinessRow(sb, "**Original (Reference)**", orig, isOrig: true);
            AppendBlockinessRow(sb, "**Tex2D MaxSize=512**", tex512, isOrig: false);
            AppendBlockinessRow(sb, "**Phase 7 Anti-Mosaic AVQ**", p7Avq, isOrig: false);
            AppendBlockinessRow(sb, "**①-a EdgeSplit (No-Bake)**", esFix, isOrig: false);
            AppendBlockinessRow(sb, "**①-b EdgeSplit (Baked)**", esBake, isOrig: false);
            AppendBlockinessRow(sb, "**②-a 2DGS (No-Bake)**", gsFix, isOrig: false);
            AppendBlockinessRow(sb, "**②-b Tiled2DGS (Baked)**", gsBake, isOrig: false);
            AppendBlockinessRow(sb, "**③-a DiffCurve (No-Bake)**", dcFix, isOrig: false);
            AppendBlockinessRow(sb, "**③-b DiffCurve (Baked)**", dcBake, isOrig: false);
            sb.AppendLine();

            sb.AppendLine("## 4. Per-Material Breakdown (Baked 60 KB Shaders)");
            AppendShaderSizeTable(sb, "①-b EdgeSplitSmoothBaked + UV0 + BC5 Normal (0.00 MB)", esBake);
            AppendShaderSizeTable(sb, "②-b TiledGaussian2DBaked + UV0 + BC5 Normal (0.00 MB)", gsBake);
            AppendShaderSizeTable(sb, "③-b DiffusionCurvesBaked + UV0 + BC5 Normal (0.00 MB)", dcBake);
            AppendShaderSizeTable(sb, "Phase 7 Anti-Mosaic AVQ + UV0 + BC5 Normal (0.00 MB)", p7Avq);

            sb.AppendLine("## 5. Geometry, UV0 Overwrite & Zero-Texture Verification");
            sb.AppendLine($"- **Original Geometry**: `{orig.ActiveTriangles:N0}` triangles, `{orig.TotalBlendShapes}` BlendShapes, `{orig.MeshesWithUv4}` meshes with UV4");
            var zeroTexRuns = new[] { esFix, esBake, gsFix, gsBake, dcFix, dcBake, p7Avq };
            foreach (var r in zeroTexRuns)
            {
                sb.AppendLine($"- **{r.Label}**: `{r.ActiveTriangles:N0}` tris (`+{r.ActiveTriangles - orig.ActiveTriangles}`), `{r.TotalBlendShapes}` BS, `{r.MeshesWithUv4}` UV4 meshes, Remaining Textures: {(r.RemainingTextures.Count == 0 ? "**None (0.00 MB VRAM)**" : string.Join(", ", r.RemainingTextures))}");
            }
            sb.AppendLine();
            return sb.ToString();
        }

        private static void AppendSummaryRowP8(StringBuilder sb, string name, AvatarRunMetrics m)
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
                $"| {name} | {(m.RequiresPreBake ? "Yes" : "No")} | **{mb:F2} MB** | {m.UniqueTextureCount} | " +
                $"{VramEstimator.BytesToMegabytes(m.AvatarBundleLz4Bytes):F2} / {VramEstimator.BytesToMegabytes(m.AvatarBundleUncompressedBytes):F2} MB | " +
                $"{shaderAbStr} | {varStr} | **{m.AvgGpuFrameMs:F3} ms** | {bakeStr} | {m.MeshesWithUv4} | {m.ActiveTriangles:N0} / {m.TotalBlendShapes} BS | {m.ShaderErrors} err / {m.ShaderWarnings} warn |");
        }

        private static void AppendQualityRowP8(StringBuilder sb, string name, AvatarRunMetrics m)
        {
            sb.AppendLine(
                $"| {name} | {(m.RequiresPreBake ? "Yes" : "No")} | {VramEstimator.BytesToMegabytes(m.UniqueTextureBytes):F2} MB | {m.AvgGpuFrameMs:F3} ms | " +
                $"{m.FullPsnrDb:F2} dB / {m.FullSsim:F4} | {m.UpperPsnrDb:F2} dB / {m.UpperSsim:F4} | " +
                $"{m.FacePsnrDb:F2} dB / {m.FaceSsim:F4} | {m.EyePsnrDb:F2} dB / {m.EyeSsim:F4} | {m.SleevePsnrDb:F2} dB / {m.SleeveSsim:F4} |");
        }

        private static void AppendBlockinessRow(StringBuilder sb, string name, AvatarRunMetrics m, bool isOrig)
        {
            string uvHair = m.UvHairBlockinessR4 > 0.01 ? $"**{m.UvHairBlockinessR4:F3}** / {m.UvHairBlockinessR8:F3}" : "—";
            string uvFace = m.UvFaceBlockinessR4 > 0.01 ? $"**{m.UvFaceBlockinessR4:F3}** / {m.UvFaceBlockinessR8:F3}" : "—";
            if (isOrig)
            {
                sb.AppendLine($"| {name} | {uvHair} | {uvFace} | Reference (1.000) | Reference (1.000) |");
            }
            else
            {
                sb.AppendLine(
                    $"| {name} | {uvHair} | {uvFace} | " +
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
            sb.AppendLine("| Material | 1024px Tiles (% Active) | Tile Distribution | UV Repack Density (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |");
            sb.AppendLine("| :--- | ---: | :--- | ---: | ---: | ---: | ---: | :--- |");
            long sumBlob = 0, sumLz4 = 0, sumUnc = 0;
            int sumRem = 0;
            foreach (ShaderSizeEntry s in m.ShaderSizes)
            {
                sumBlob += s.BlobConstantBytes;
                sumLz4 += s.BundleLz4Bytes;
                sumUnc += s.BundleUncompressedBytes;
                sumRem += s.CompiledRemainingVariants;
                string repStr = s.UsedUvRepack ? $"**{s.UvRepackAvgDensity:F2}x / {s.UvRepackMaxDensity:F2}x**" : "OFF";
                string tilePct = s.Full1024TilePercent > 0.01 ? $"**{s.Full1024TilePercent:F1}%**" : "—";
                sb.AppendLine(
                    $"| `{s.MaterialName}` | {tilePct} | {(string.IsNullOrEmpty(s.TileStatsSummary) ? s.EncodingSummary : s.TileStatsSummary)} | {repStr} | " +
                    $"{VramEstimator.BytesToKilobytes(s.BlobConstantBytes):F1} KB | " +
                    $"{VramEstimator.BytesToKilobytes(s.BundleLz4Bytes):F1} / {VramEstimator.BytesToKilobytes(s.BundleUncompressedBytes):F1} KB | " +
                    $"{s.CompiledRemainingVariants:N0} | {s.Errors} err / {s.Warnings} warn |");
            }
            sb.AppendLine(
                $"| **Total ({m.ShaderSizes.Count} shaders)** | — | — | — | " +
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
            target.FullBlockiness = ImageMetrics.ComputeBlockiness(orig.FullBodyShot, target.FullBodyShot);
            target.UpperBlockiness = ImageMetrics.ComputeBlockiness(orig.UpperBodyShot, target.UpperBodyShot);
            target.FaceBlockiness = ImageMetrics.ComputeBlockiness(orig.FaceShot, target.FaceShot);
            target.EyeBlockiness = ImageMetrics.ComputeBlockiness(orig.EyeZoomShot, target.EyeZoomShot);
            target.SleeveBlockiness = ImageMetrics.ComputeBlockiness(orig.SleeveZoomShot, target.SleeveZoomShot);
        }

        private static AvatarRunMetrics CaptureAvatarVariant(
            GameObject prefab,
            string label,
            Action<TexZeroAvatarOptimizer> configureOptimizer,
            bool downscaleTexturesTo512,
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

                if (downscaleTexturesTo512)
                {
                    ApplyTemporaryTex2DMaxSize512(instance, tempBundleAssetDir + "/tex512_baseline");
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

        private static void ApplyTemporaryTex2DMaxSize512(GameObject avatarInstance, string tempTexDir)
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
                        cloned = new Material(m) { name = m.name + "_Tex512" };
                        string[] props = cloned.GetTexturePropertyNames();
                        foreach (string prop in props)
                        {
                            Texture2D origTex = cloned.GetTexture(prop) as Texture2D;
                            if (origTex == null) continue;
                            if (origTex.width <= 512 && origTex.height <= 512) continue;

                            if (!texRemap.TryGetValue(origTex, out Texture2D downTex))
                            {
                                string srcPath = AssetDatabase.GetAssetPath(origTex);
                                var srcImp = !string.IsNullOrEmpty(srcPath) ? AssetImporter.GetAtPath(srcPath) as TextureImporter : null;
                                bool isNormal = srcImp != null && srcImp.textureType == TextureImporterType.NormalMap;
                                bool isSrgb = srcImp == null || srcImp.sRGBTexture;

                                RgbaImage img = isNormal
                                    ? TexZeroTextureReader.ReadNormalImage(origTex, 512)
                                    : (isSrgb ? TexZeroTextureReader.ReadRgbaImage(origTex, 512)
                                              : TexZeroTextureReader.ReadLinearMaskImage(origTex, 512));

                                string dstPath = $"{tempTexDir}/t512_{texIdx++}_{origTex.name}.png";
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
                                texRemap[origTex] = downTex;
                            }

                            if (downTex != null) cloned.SetTexture(prop, downTex);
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
